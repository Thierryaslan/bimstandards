using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Autodesk.Revit.DB;

namespace SyntheseTrous
{
    /// <summary>Une ligne du suivi Excel.</summary>
    public sealed class Sujet
    {
        public const string Arbitrer = "À arbitrer", Reservation = "Réservation", Ignorer = "À ignorer";
        public string Numero = "", Tri = "", Titre = "", Lots = "", Trou = "", Responsable = "", Commentaire = "";
        public string APart = ""; // lot mis dans son propre onglet, souvent l'architecture
        public List<Endroit> Endroits = [];
    }

    /// <summary>Un endroit en conflit : un repère dans Revit, une ligne dans la liste. Un sujet peut en avoir plusieurs.</summary>
    public sealed class Endroit
    {
        public Sujet Sujet = new();
        public int Rang = 1;
        public P Point;     // dans les coordonnées du rapport, en mètres
        public P Place;     // dans la maquette ouverte, connu après Localisation.Caler
        public string Niveau = "", Files = "";
        public int? EnfoncementMm;
        public List<(string Fichier, long Id)> Objets = [];
        public string Numero => Sujet.Endroits.Count > 1 ? $"{Sujet.Numero} · {Rang}/{Sujet.Endroits.Count}" : Sujet.Numero;
    }

    /// <summary>Lit suivi-clash.xlsx, même ouvert dans Excel. Ne l'écrit jamais.</summary>
    public static class Suivi
    {
        const double MemeEndroit = 0.5; // mètres

        public static List<Sujet> Lire(string chemin)
        {
            Dictionary<string, List<Ligne>> onglets;
            try
            {
                using var flux = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var zip = new ZipArchive(flux, ZipArchiveMode.Read);
                onglets = Onglets(zip);
            }
            catch (Exception e) when (e is InvalidDataException or XmlException or FormatException or KeyNotFoundException or NullReferenceException or ArgumentException or InvalidOperationException)
            {
                throw new InvalidDataException("Ce fichier n'est pas un classeur Excel (.xlsx) lisible.");
            }
            if (!onglets.ContainsKey("Sujets") || !onglets.TryGetValue("Détail", out var detail))
                throw new InvalidDataException("Ce classeur n'est pas un suivi des clashs : il manque les onglets Sujets et Détail.");

            var clashs = detail.ToLookup(l => l["N°"]);
            var sujets = new List<Sujet>();
            foreach (var onglet in onglets.Where(o => o.Key == "Sujets" || o.Key.StartsWith("Sujets ", StringComparison.Ordinal)))
                foreach (var l in onglet.Value.Where(l => l["N°"] != ""))
                {
                    var s = new Sujet
                    {
                        Numero = l["N°"], Titre = l["Sujet"], Lots = l["Lots"], Trou = l["Trou dans Revit"], Responsable = l["Responsable"], Commentaire = l["Commentaire"],
                        Tri = l["Tri validé"] is Sujet.Arbitrer or Sujet.Reservation or Sujet.Ignorer ? l["Tri validé"] : l["Tri proposé"],
                        APart = onglet.Key.Length > 6 ? onglet.Key.Substring(7) : "",
                    };
                    Regrouper(s, clashs[s.Numero]);
                    sujets.Add(s);
                }
            return sujets;
        }

        /// <summary>Le clash le plus enfoncé donne la place du repère. Ceux qui sont tout près le partagent.</summary>
        static void Regrouper(Sujet s, IEnumerable<Ligne> clashs)
        {
            foreach (var c in clashs.OrderBy(c => Nombre(c["Distance (mm)"]) ?? 0))
            {
                if (Nombre(c["X (m)"]) is not { } x || Nombre(c["Y (m)"]) is not { } y || Nombre(c["Z (m)"]) is not { } z) continue;
                var point = new P(x, y, z);
                var e = s.Endroits.Find(e => (e.Point - point).Norme <= MemeEndroit);
                if (e == null)
                    s.Endroits.Add(e = new Endroit
                    {
                        Sujet = s, Point = point, Rang = s.Endroits.Count + 1, Niveau = c["Niveau"], Files = c["Repère"],
                        EnfoncementMm = Nombre(c["Distance (mm)"]) is < 0 and { } d ? (int)Math.Round(-d, MidpointRounding.AwayFromZero) : null,
                    });
                foreach (var n in new[] { "1", "2" })
                    if (long.TryParse(c["ID " + n], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && !e.Objets.Contains((c["Fichier " + n], id)))
                        e.Objets.Add((c["Fichier " + n], id));
            }
        }

        static double? Nombre(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;

        /// <summary>Une ligne d'un onglet. Une colonne absente ou une case vide donne un texte vide.</summary>
        sealed class Ligne(Dictionary<int, string> entete, Dictionary<int, string> cases)
        {
            readonly Dictionary<string, string> valeurs = entete.Where(c => c.Value != "").GroupBy(c => c.Value)
                .ToDictionary(g => g.Key, g => cases.TryGetValue(g.First().Key, out var v) ? v : "");
            public string this[string colonne] => valeurs.TryGetValue(colonne, out var v) ? v : "";
        }

        static Dictionary<string, List<Ligne>> Onglets(ZipArchive zip)
        {
            XDocument? Ouvrir(string nom)
            {
                if (zip.GetEntry(nom) is not { } entree) return null;
                using var flux = entree.Open();
                return XDocument.Load(flux);
            }
            static IEnumerable<XElement> Tous(XContainer? x, string nom) => x?.Descendants().Where(e => e.Name.LocalName == nom) ?? [];
            // Un texte peut être coupé en morceaux de polices différentes. rPh est une aide à la prononciation, pas du texte.
            static string Texte(XElement x) => string.Concat(Tous(x, "t").Where(t => t.Parent!.Name.LocalName != "rPh").Select(t => t.Value));

            var classeur = Ouvrir("xl/workbook.xml") ?? throw new InvalidDataException();
            var liens = Tous(Ouvrir("xl/_rels/workbook.xml.rels"), "Relationship").ToDictionary(r => r.Attribute("Id")!.Value, r => r.Attribute("Target")!.Value);
            var partages = Tous(Ouvrir("xl/sharedStrings.xml"), "si").Select(Texte).ToList();

            string Valeur(XElement c)
            {
                var type = c.Attribute("t")?.Value;
                if (type == "inlineStr") return Texte(c);
                var v = c.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value ?? "";
                return type == "s" && v != "" ? partages[int.Parse(v, CultureInfo.InvariantCulture)] : type == "e" ? "" : v;
            }
            static int Colonne(string reference) => reference.TakeWhile(char.IsLetter).Aggregate(0, (n, l) => n * 26 + (l - 'A' + 1)) - 1;

            var onglets = new Dictionary<string, List<Ligne>>();
            foreach (var o in Tous(classeur, "sheet"))
            {
                var nom = o.Attribute("name")!.Value;
                if (nom != "Détail" && !nom.StartsWith("Sujets", StringComparison.Ordinal)) continue;
                var cible = liens[o.Attributes().First(a => a.Name.LocalName == "id").Value];
                var feuille = Ouvrir(cible.StartsWith("/") ? cible.Substring(1) : "xl/" + cible) ?? throw new InvalidDataException();
                var rangs = Tous(feuille, "row").Select(r =>
                {
                    var cases = new Dictionary<int, string>();
                    var suivante = 0;
                    foreach (var c in r.Elements().Where(e => e.Name.LocalName == "c"))
                    {
                        var j = c.Attribute("r") is { } a ? Colonne(a.Value) : suivante;
                        cases[j] = Valeur(c).Trim();
                        suivante = j + 1;
                    }
                    return cases;
                }).Where(r => r.Count > 0).ToList();
                onglets[nom] = rangs.Count == 0 ? [] : rangs.Skip(1).Select(r => new Ligne(rangs[0], r)).ToList();
            }
            return onglets;
        }
    }

    /// <summary>Retrouve les clashs du suivi dans la maquette ouverte. Ne modifie rien.</summary>
    public sealed class Localisation(List<Maquette> maquettes)
    {
        const double Marge = 0.5, Contact = 0.05; // mètres
        readonly Maquette ouverte = maquettes[0];

        /// <summary>Les maquettes dont un objet du suivi peut venir. « sure » : le nom correspond, à l'indice ou au nom d'utilisateur près.</summary>
        (List<Maquette> Maquettes, bool Sure) Origines(string fichier)
        {
            static string Nu(string nom) => nom.Split([" : "], StringSplitOptions.None)[0].Replace(".rvt", "");
            var memes = maquettes.Where(m => Nu(m.Nom).Equals(Nu(fichier), StringComparison.OrdinalIgnoreCase)).ToList();
            if (memes.Count == 0 && fichier != "") memes = maquettes.Where(m => Memoire.MemeMaquette(m.Nom, fichier)).ToList();
            return memes.Count > 0 ? (memes, true) : ([ouverte], false);
        }

        static (P Min, P Max)? Boite(Maquette m, long id) => m.Doc.GetElement(Lecture.Id(id)) is { } e ? Detection.Boite(m, e) : null;

        static bool Contient((P Min, P Max) b, P p, double marge) => p.X >= b.Min.X - marge && p.X <= b.Max.X + marge && p.Y >= b.Min.Y - marge
            && p.Y <= b.Max.Y + marge && p.Z >= b.Min.Z - marge && p.Z <= b.Max.Z + marge;

        /// <summary>
        /// Le suivi peut être en coordonnées partagées ou en coordonnées du projet. Garde celles où les clashs tombent sur leurs objets,
        /// et place les endroits. Juste = false : aucune ne convient, rien ne doit être posé.
        /// </summary>
        public (bool Juste, int Retrouves, int Verifiables) Caler(List<Endroit> endroits)
        {
            var boites = endroits.Select(e => e.Objets.SelectMany(o => Origines(o.Fichier).Maquettes.Select(m => Boite(m, o.Id))).Where(b => b != null).Select(b => b!.Value).ToList()).ToList();
            var verifiables = boites.Count(b => b.Count > 0);
            var (repere, retrouves) = Lecture.Reperes(ouverte.Doc).Values
                .Select(r => (Repere: r, Nombre: endroits.Zip(boites, (e, b) => b.Any(x => Contient(x, r.Retrouver(e.Point), Marge))).Count(ok => ok)))
                .OrderByDescending(x => x.Nombre).First(); // à égalité, les coordonnées partagées : ce sont celles du plugin
            // Des réseaux ont pu être déplacés depuis : un sur quatre à sa place suffit. Avec de mauvaises coordonnées, il n'y en a presque aucun.
            var juste = retrouves > 0 && retrouves * 4 >= verifiables;
            if (juste) foreach (var e in endroits) e.Place = repere.Retrouver(e.Point);
            return (juste, retrouves, verifiables);
        }

        /// <summary>
        /// Les réseaux de la maquette ouverte à sélectionner : par leur ID, même s'ils ont été déplacés depuis. Un ID venu d'un autre fichier ne
        /// compte pas, car il peut désigner un autre objet ici. S'il n'en reste aucun, ceux qui passent à cet endroit.
        /// </summary>
        public List<Element> Reseaux(Endroit endroit)
        {
            var parId = endroit.Objets.Where(o => Origines(o.Fichier) is (var m, true) && m.Contains(ouverte)).Select(o => ouverte.Doc.GetElement(Lecture.Id(o.Id)))
                .OfType<Element>().Where(e => Decoupage.EstReseau(Detection.Categorie(e))).ToList();
            if (parId.Count > 0) return parId;
            var p = endroit.Place;
            var point = new XYZ(p.X / Lecture.Pied, p.Y / Lecture.Pied, p.Z / Lecture.Pied);
            return new FilteredElementCollector(ouverte.Doc).WherePasses(new BoundingBoxContainsPointFilter(point, Contact / Lecture.Pied)).WhereElementIsNotElementType()
                .ToElements().Where(e => Decoupage.EstReseau(Detection.Categorie(e))).ToList();
        }
    }
}
