using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using Autodesk.Revit.DB;

namespace SyntheseTrous
{
    /// <summary>Écrit les conflits comme un rapport XML de Navisworks, avec des informations en plus. tri-clash lit les deux.</summary>
    public static class Rapport
    {
        static string N(double v, string format = "0.0000") => v.ToString(format, CultureInfo.InvariantCulture);

        static (string Famille, string Type, string Matiere) Decrire(Document doc, Element e)
        {
            var type = doc.GetElement(e.GetTypeId()) as ElementType;
            var matiere = "";
            foreach (var p in new[] { BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM, BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM })
                if (e.get_Parameter(p)?.AsElementId() is { } id && doc.GetElement(id) is MEPSystemType systeme) // soufflage, reprise...
                    matiere = new[] { doc.GetElement(systeme.MaterialId)?.Name, systeme.Abbreviation, systeme.Name }.First(n => !string.IsNullOrWhiteSpace(n))!;
            return (type?.FamilyName ?? "", type?.Name ?? e.Name, matiere);
        }

        public static void Ecrire(string chemin, string maquette, Resultat resultat, Zone zone, double tolerance, Repere partage)
        {
            using var x = XmlWriter.Create(chemin, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) });
            string Propre(string s) => new(s.Where(XmlConvert.IsXmlChar).ToArray());
            void Balise(string nom, string? texte, params (string Nom, string Valeur)[] attributs)
            {
                x.WriteStartElement(nom);
                foreach (var (n, v) in attributs) x.WriteAttributeString(n, Propre(v));
                if (texte != null) x.WriteString(Propre(texte));
                x.WriteEndElement();
            }
            void Point(string nom, P p)
            {
                var q = partage.Placer(p);
                Balise(nom, null, ("x", N(q.X)), ("y", N(q.Y)), ("z", N(q.Z)));
            }
            void Cote(string nom, string lot, Maquette m)
            {
                x.WriteStartElement(nom);
                x.WriteAttributeString("elements", m.Objets.Count.ToString(CultureInfo.InvariantCulture));
                if (m.Ouverte) x.WriteAttributeString("ouverte", "oui"); // des réseaux copiés : ils ne disent rien de ceux restés en lien
                x.WriteStartElement("clashselection");
                Balise("locator", "maquettes/" + lot);
                x.WriteEndElement();
                x.WriteEndElement();
            }
            void Element(Objet o)
            {
                var (e, doc) = (o.Element, o.Maquette.Doc);
                var (famille, type, matiere) = Decrire(doc, e);
                var niveau = (doc.GetElement(e.LevelId) as Level)?.Name ?? "";
                x.WriteStartElement("clashobject");
                if (o.Forme is { } forme) x.WriteAttributeString("taille_m", string.Join(" x ", new[] { forme.Max.X - forme.Min.X, forme.Max.Y - forme.Min.Y, forme.Max.Z - forme.Min.Z }.Select(v => N(v, "0.00"))));
                if (o.SousCategories.Count > 0) x.WriteAttributeString("sous_categories", Propre(string.Join(" ; ", o.SousCategories)));
                if (o.Copie != null) x.WriteAttributeString("copie", Lecture.Numero(o.Copie.Element.Id).ToString(CultureInfo.InvariantCulture)); // peut-être l'ancien emplacement d'un réseau déplacé
                x.WriteStartElement("objectattribute");
                Balise("name", "ID d'élément");
                Balise("value", Lecture.Numero(e.Id).ToString(CultureInfo.InvariantCulture));
                x.WriteEndElement();
                if (niveau != "") Balise("layer", niveau);
                x.WriteStartElement("pathlink");
                var noeuds = new List<string> { "Fichier", AvecExtension(maquette) };
                if (!o.Maquette.Ouverte) noeuds.Add(o.Maquette.Nom);
                if (niveau != "") noeuds.Add(niveau);
                noeuds.AddRange([e.Category?.Name ?? "", famille, type]);
                if (matiere != "") noeuds.AddRange([famille, matiere]);
                foreach (var n in noeuds) Balise("node", n);
                x.WriteEndElement();
                x.WriteEndElement();
            }

            x.WriteStartElement("exchange");
            x.WriteAttributeString("units", "m");
            x.WriteAttributeString("filename", Propre(AvecExtension(maquette)));
            x.WriteAttributeString("source", "plugin-revit");
            x.WriteAttributeString("version", "1");
            var (bas, haut) = zone.Altitudes;
            x.WriteStartElement("zone");
            x.WriteAttributeString("bas", N(partage.Placer(new P(0, 0, bas)).Z));
            x.WriteAttributeString("haut", N(partage.Placer(new P(0, 0, haut)).Z));
            foreach (var p in zone.Contour) Point("point", p);
            x.WriteEndElement();
            foreach (var g in resultat.SansForme.OrderByDescending(g => g.Value)) Balise("sans_forme", g.Key, ("nombre", g.Value.ToString(CultureInfo.InvariantCulture)));

            if (resultat.Lumieres > 0) Balise("lumieres", null, ("nombre", resultat.Lumieres.ToString(CultureInfo.InvariantCulture)));
            if (resultat.Demolis > 0) Balise("demolis", null, ("nombre", resultat.Demolis.ToString(CultureInfo.InvariantCulture)));
            if (resultat.Liens.Count + resultat.SansOriginal.Count > 0)
            {
                string Id(Objet o) => Lecture.Numero(o.Element.Id).ToString(CultureInfo.InvariantCulture);
                x.WriteStartElement("copies");
                foreach (var (nom, n) in new[] { ("remplaces", resultat.Remplaces), ("deplaces", resultat.Deplaces), ("incertains", resultat.Incertains), ("sans_original", resultat.SansOriginal.Count) })
                    x.WriteAttributeString(nom, n.ToString(CultureInfo.InvariantCulture));
                foreach (var (o, ecart) in resultat.Liens) // de quoi vérifier la reconnaissance, réseau par réseau
                    Balise("copie", null, ("id", Id(o.Copie!)), ("original", Id(o)), ("sur", o.CopieSure ? "oui" : "non"), ("ecart_mm", N(ecart * 1000, "0")));
                foreach (var o in resultat.SansOriginal)
                {
                    var (famille, type, _) = Decrire(o.Maquette.Doc, o.Element);
                    Balise("sans_original", null, ("id", Id(o)), ("nom", $"{o.Element.Category?.Name} / {famille} / {type}"));
                }
                x.WriteEndElement();
            }
            x.WriteStartElement("batchtest");
            x.WriteStartElement("clashtests");
            var rangs = new Dictionary<string, int>(); // deux maquettes d'un même lot : deux tests du même nom, des numéros qui se suivent
            foreach (var t in resultat.Tests)
            {
                x.WriteStartElement("clashtest");
                x.WriteAttributeString("name", Propre(t.Nom));
                x.WriteAttributeString("test_type", "hard");
                x.WriteAttributeString("tolerance", N(tolerance));
                Cote("left", t.LotA, t.A);
                Cote("right", t.LotB, t.B);
                x.WriteStartElement("clashresults");
                rangs.TryGetValue(t.Nom, out var rang);
                foreach (var c in t.Conflits)
                {
                    x.WriteStartElement("clashresult");
                    x.WriteAttributeString("name", $"Conflit{++rang}");
                    x.WriteAttributeString("status", "new");
                    x.WriteAttributeString("distance", N(-Detection.Enfoncement(c)));
                    x.WriteStartElement("clashpoint");
                    Point("pos3f", c.Contact.Point);
                    x.WriteEndElement();
                    Balise("gridlocation", $"{c.Repere} : {c.Niveau}");
                    if (c.Passage is { } p)
                    {
                        x.WriteStartElement("passage");
                        x.WriteAttributeString("traverse", p.Etat);
                        x.WriteAttributeString("forme", p.Forme);
                        x.WriteAttributeString("largeur_mm", p.LargeurMm.ToString(CultureInfo.InvariantCulture));
                        x.WriteAttributeString("hauteur_mm", p.HauteurMm.ToString(CultureInfo.InvariantCulture));
                        Point("axe", p.Axe);
                        x.WriteEndElement();
                    }
                    x.WriteStartElement("clashobjects");
                    Element(c.A);
                    Element(c.B);
                    x.WriteEndElement();
                    x.WriteEndElement();
                }
                rangs[t.Nom] = rang;
                x.WriteEndElement();
                x.WriteEndElement();
            }
            x.WriteEndElement();
            x.WriteEndElement();
            foreach (var liste in resultat.Trous) Balise("trous", liste);
            x.WriteEndElement();
        }

        static string AvecExtension(string titre) => titre.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase) ? titre : titre + ".rvt";
    }

    /// <summary>Retient les choix d'une fois sur l'autre, même quand une maquette change d'indice. Reste sur l'ordinateur.</summary>
    public static class Memoire
    {
        public static string Chemin => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SyntheseTrous", "clashs.txt");

        static readonly Dictionary<string, string> Codes = new(StringComparer.OrdinalIgnoreCase)
        {
            ["CVC"] = "CVC", ["HVAC"] = "CVC", ["PLB"] = "PLB", ["PLO"] = "PLB", ["ELE"] = "ELE", ["ELEC"] = "ELE", ["CFO"] = "ELE", ["CFA"] = "ELE", ["SPK"] = "SPK",
            ["FLS"] = "FLS", ["STR"] = "STR", ["GO"] = "STR", ["CM"] = "CM", ["ARC"] = "ARC", ["ARCH"] = "ARC", ["ARCHI"] = "ARC",
        };

        static string[] Morceaux(string nom) => nom.Split([" : "], StringSplitOptions.None)[0].Replace(".rvt", "").Split('_', '-', ' ');

        /// <summary>« PRJ_7010_CVC_01_0023 » et « PRJ_7010_CVC_01_0024 » : même début, donc même maquette.</summary>
        public static bool MemeMaquette(string a, string b)
        {
            string[] Couper(string nom) => nom.Split([Decoupage.Separateur], 2, StringSplitOptions.None);
            string[] da = Couper(a), db = Couper(b);
            if (da.Length != db.Length || !da.Skip(1).SequenceEqual(db.Skip(1), StringComparer.OrdinalIgnoreCase)) return false; // deux parties différentes
            string[] x = Morceaux(da[0]), y = Morceaux(db[0]);
            var n = Math.Min(4, Math.Max(2, Math.Min(x.Length, y.Length) - 1));
            return x.Take(n).SequenceEqual(y.Take(n), StringComparer.OrdinalIgnoreCase);
        }

        public static string DevinerLot(string nom) => Morceaux(nom).Select(m => Codes.TryGetValue(m, out var lot) ? lot : "").FirstOrDefault(l => l != "") ?? "";

        public static List<string[]> Lire(string chemin)
        {
            try { return File.ReadAllLines(chemin).Select(l => l.Split('\t')).Where(l => l.Length == 4).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        }

        /// <summary>Les projets précédents restent dans le fichier. Une ligne : réseau, en face, lot, maquette.</summary>
        public static void Ecrire(string chemin, List<string[]> lignes)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
                var autres = Lire(chemin).Where(a => !lignes.Any(l => MemeMaquette(l[3], a[3])));
                File.WriteAllLines(chemin, lignes.Concat(autres).Take(500).Select(l => string.Join("\t", l.Select(c => c.Replace('\t', ' ')))));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // seulement un confort : rien n'est perdu
        }
    }
}
