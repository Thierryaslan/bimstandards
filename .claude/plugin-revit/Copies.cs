using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

namespace SyntheseTrous
{
    /// <summary>
    /// Quand seuls les réseaux à corriger sont copiés dans la maquette ouverte, leur original reste dans le lien, à son ancienne place.
    /// Relie chaque copie à son original, pour ne plus compter celui-ci. Revit n'en garde aucune trace : on compare les extrémités.
    /// Un original n'est écarté que si on est sûr. Dans le doute, il reste contrôlé et le rapport le signale.
    /// </summary>
    public static class Copies
    {
        const double Pareil = 0.002, MemeVolume = 0.005, Portee = 2, Proche = 0.5, Voisinage = 10; // mètres

        static readonly BuiltInParameter[] Tailles =
        [
            BuiltInParameter.RBS_CURVE_DIAMETER_PARAM, BuiltInParameter.RBS_CURVE_WIDTH_PARAM, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM,
            BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM, BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM,
        ];

        /// <summary>De quoi reconnaître un objet : ses extrémités, ou son point de pose, et son type.</summary>
        sealed class Trace(Objet objet, P[] points)
        {
            public readonly Objet Objet = objet;
            public readonly P[] Points = points;
            public readonly string Taille = LireTaille(objet.Element), Nom = LireNom(objet), Systeme = LireSysteme(objet);
            public bool Libre => Objet.Copie == null;

            static string LireSysteme(Objet o) => string.Join("", new[] { BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM, BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM }
                .Select(p => o.Element.get_Parameter(p)?.AsElementId() is { } id ? o.Maquette.Doc.GetElement(id)?.Name : ""));

            /// <summary>« 200 mmø-160 mmø » et « 200ø-160ø » : l'écriture dépend des unités de chaque maquette.</summary>
            static string LireTaille(Element e)
            {
                var cotes = string.Join("-", Tailles.Select(t => e.get_Parameter(t)).Where(p => p is { HasValue: true }).Select(p => Math.Round(p!.AsDouble() * Lecture.Pied * 1000)));
                return cotes != "" ? cotes : string.Join("-", Regex.Matches(e.get_Parameter(BuiltInParameter.RBS_CALCULATED_SIZE)?.AsString() ?? "", @"\d+").Cast<Match>().Select(m => m.Value));
            }

            /// <summary>
            /// En collant, Revit peut renommer « Coude » en « Coude1 », ou prendre une famille déjà là. Le nom ne sert donc que pour un objet sans taille,
            /// et sans son préfixe : « CVC_Radiateur » et « 1301_GCL_Radiateur » sont le même appareil.
            /// </summary>
            static string LireNom(Objet o)
            {
                var type = o.Maquette.Doc.GetElement(o.Element.GetTypeId()) as ElementType;
                string Net(string? nom) => (nom ?? "").TrimEnd("0123456789 ".ToCharArray());
                return Net(type?.FamilyName?.Split('_').Last()) + "|" + Net(type?.Name);
            }

            /// <summary>Un appareil, sans taille dans Revit. Son volume n'est lu que s'il faut le comparer.</summary>
            public bool Appareil => Points.Length == 1 && Taille == "";
            readonly Lazy<Maillage?> volume = new(() =>
            {
                var lumieres = 0;
                try { return Detection.Mailler(objet, new Options { DetailLevel = ViewDetailLevel.Fine }, ref lumieres); }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
            });
            static P Milieu(P a, P b) => (a + b) * 0.5;
            public P Boite => Milieu(Objet.Min, Objet.Max);
            bool MemesCotes(Trace autre) => volume.Value is { } a && autre.volume.Value is { } b
                && (a.Max - a.Min - (b.Max - b.Min)) is var d && Math.Max(Math.Abs(d.X), Math.Max(Math.Abs(d.Y), Math.Abs(d.Z))) <= MemeVolume;
            /// <summary>Le même volume, à cet écart près : même si la famille est posée par un autre point.</summary>
            public bool VolumeSuit(Trace copie, P ecart) => Appareil && copie.Appareil && (Boite + ecart - copie.Boite).Norme <= Proche && MemesCotes(copie)
                && (Milieu(volume.Value!.Min, volume.Value.Max) + ecart - Milieu(copie.volume.Value!.Min, copie.volume.Value.Max)).Norme <= MemeVolume;

            public bool Droit => Points.Length == 2;
            public bool Comme(Trace autre) => Points.Length == autre.Points.Length && Taille == autre.Taille && (Taille != "" || Nom == autre.Nom || Appareil && MemesCotes(autre));
            public bool Ici(Trace autre) => Points.Length == autre.Points.Length && Ecart(autre) <= Pareil && (Points[Points.Length - 1] - autre.Points[Points.Length - 1]).Norme <= Pareil;
            public double Ecart(Trace autre) => (Points[0] - autre.Points[0]).Norme;
            /// <summary>Même longueur et même direction : l'un est l'autre, déplacé d'un bloc.</summary>
            public bool Parallele(Trace autre) => !Droit || (Points[1] - Points[0] - (autre.Points[1] - autre.Points[0])).Norme <= Pareil;
            public bool MemeDirection(Trace autre)
            {
                P a = Points[1] - Points[0], b = autre.Points[1] - autre.Points[0];
                return a.Norme > Pareil && b.Norme > Pareil && a.Unitaire.Vectoriel(b.Unitaire).Norme < 0.001 && a.Scalaire(b) > 0;
            }
        }

        /// <summary>Parmi des réseaux possibles, ceux du même système : l'aller et le retour côte à côte. Pas du même nom : Revit a pu le changer en collant.</summary>
        static List<Trace> Preferer(List<Trace> liste, Trace c) => liste.Where(o => o.Systeme == c.Systeme).ToList() is { Count: > 0 } mieux ? mieux : liste;

        /// <summary>Côte à côte à moins de 50 cm, sur au moins la moitié du plus court.</summary>
        static bool Longe(Trace o, Trace c)
        {
            P u = c.Points[1] - c.Points[0], v = o.Points[1] - o.Points[0];
            if (u.Norme <= Pareil || v.Norme <= Pareil || u.Unitaire.Vectoriel(v.Unitaire).Norme > 0.02) return false;
            double[] le_long = [.. o.Points.Select(p => (p - c.Points[0]).Scalaire(u.Unitaire)).OrderBy(x => x)];
            var ecart = o.Points[0] - c.Points[0];
            return (ecart - u.Unitaire * ecart.Scalaire(u.Unitaire)).Norme <= Proche
                && Math.Min(le_long[1], u.Norme) - Math.Max(le_long[0], 0) >= Math.Min(u.Norme, v.Norme) / 2;
        }

        static Trace? Lire(Objet o)
        {
            if (!Decoupage.EstReseau(o.Categorie) || o.Element is InsulationLiningBase) return null; // l'isolant suit son tuyau
            return o.Element.Location switch
            {
                LocationCurve { Curve: { IsBound: true } c } => new(o, [o.Maquette.Placer(c.GetEndPoint(0)), o.Maquette.Placer(c.GetEndPoint(1))]),
                LocationPoint p => new(o, [o.Maquette.Placer(p.Point)]),
                _ => null,
            };
        }

        /// <summary>« copies » : celles du même lot, cherchées un peu plus large que la zone, car un réseau déplacé peut en sortir.</summary>
        public static void Relier(List<Objet> originaux, List<Objet> copies, Resultat resultat)
        {
            var parCategorie = originaux.Select(Lire).OfType<Trace>().ToLookup(t => t.Objet.Categorie);
            var restantes = copies.Select(Lire).OfType<Trace>().ToList();
            var deplacements = new List<(P Ecart, P Ou)>();
            var bouges = new HashSet<Objet>();

            void Lier(Trace original, Trace copie, bool sur)
            {
                (original.Objet.Copie, original.Objet.CopieSure) = (copie.Objet, sur);
                if (sur && !original.Ici(copie)) bouges.Add(original.Objet);
            }
            // Au même endroit : même si la personne a changé la section ou le type.
            restantes.RemoveAll(c =>
            {
                var ici = parCategorie[c.Objet.Categorie].Where(o => o.Ici(c)).ToList();
                foreach (var o in ici) if (o.Libre) Lier(o, c, true);
                return ici.Count > 0;
            });

            IEnumerable<Trace> Candidats(Trace c, double portee) => parCategorie[c.Objet.Categorie].Where(o => o.Libre && o.Ecart(c) <= portee && o.Comme(c) && o.Parallele(c));
            // Déplacé d'un bloc. Un coude ou un appareil n'a pas de longueur pour le reconnaître : il attend l'étape suivante.
            // Un réseau identique plus loin que le plus proche compte aussi : la copie peut venir de lui. Jusqu'à 10 m si elle n'est pas tout près d'un original.
            List<Trace> Possibles(Trace c)
            {
                var ici = Candidats(c, Portee).ToList();
                if (ici.Count > 0 && ici.Min(o => o.Ecart(c)) > Proche) ici = Candidats(c, Voisinage).ToList();
                return Preferer(ici, c);
            }
            var possibles = restantes.Where(c => c.Droit).ToDictionary(c => c, Possibles);
            var demandeurs = possibles.SelectMany(p => p.Value.Select(o => (Original: o, Copie: p.Key))).ToLookup(p => p.Original, p => p.Copie);
            var vues = new HashSet<Trace>();
            foreach (var depart in possibles.Keys)
            {
                // Le groupe des copies qui se disputent les mêmes originaux. Autant de copies que d'originaux : tous sont remplacés, peu importe lequel par laquelle.
                if (!vues.Add(depart)) continue;
                var groupe = new List<Trace> { depart };
                for (var i = 0; i < groupe.Count; i++) groupe.AddRange(possibles[groupe[i]].SelectMany(o => demandeurs[o]).Distinct().Where(vues.Add).ToList());
                var sources = groupe.SelectMany(c => possibles[c]).Distinct().ToList();
                if (sources.Count != groupe.Count || groupe.Select(c => c.Objet.Maquette).Distinct().Count() > 1) continue;
                P Centre(List<Trace> l) => l.Aggregate(new P(), (p, t) => p + t.Points[0]) * (1.0 / l.Count);
                var ecart = Centre(groupe) - Centre(sources);
                var ensemble = groupe.All(c => sources.Any(o => (o.Points[0] + ecart - c.Points[0]).Norme <= Pareil));
                foreach (var c in groupe)
                {
                    var o = sources.Where(s => s.Libre).OrderBy(s => (s.Points[0] + ecart - c.Points[0]).Norme).First();
                    Lier(o, c, true);
                    if (ensemble) deplacements.Add((ecart, c.Points[0]));
                    restantes.Remove(c);
                }
            }
            // Un raccord seul ne prouve rien. Trois qui ont bougé pareil, et aucun autre déplacement moitié aussi fréquent : c'est le bon.
            var points = restantes.Where(c => !c.Droit).Select(c => (Copie: c, Ecarts: Preferer(Candidats(c, Portee).ToList(), c).Select(o => c.Points[0] - o.Points[0]).ToList())).Where(p => p.Ecarts.Count > 0).ToList();
            if (points.Sum(p => p.Ecarts.Count) <= 20000) // au-delà, trop long pour ce que ça apporte
                foreach (var (c, ecarts) in points)
                {
                    var autour = points.Where(p => (p.Copie.Points[0] - c.Points[0]).Norme <= Voisinage).ToList();
                    var votes = ecarts.Select(e => (Ecart: e, Voix: autour.Count(p => p.Ecarts.Any(x => (x - e).Norme <= Pareil)))).OrderByDescending(v => v.Voix).ToList();
                    if (votes[0].Voix >= 3 && votes.Skip(1).All(v => (v.Ecart - votes[0].Ecart).Norme <= Pareil || 2 * v.Voix <= votes[0].Voix)) deplacements.Add((votes[0].Ecart, c.Points[0]));
                }
            // Déplacé comme son voisin, ou rallongé : une extrémité n'a pas bougé, ou a suivi le voisin.
            restantes.RemoveAll(c =>
            {
                var connus = deplacements.Where(d => (d.Ou - c.Points[0]).Norme <= Voisinage).Select(d => d.Ecart).ToList();
                bool Suit(P o, P q, bool surPlace) => surPlace && (o - q).Norme <= Pareil || connus.Any(e => (o + e - q).Norme <= Pareil);
                var trouves = Preferer(parCategorie[c.Objet.Categorie].Where(o => (o.Libre || o.Droit) && o.Points.Length == c.Points.Length
                    && (c.Droit ? o.MemeDirection(c) && (Suit(o.Points[0], c.Points[0], true) || Suit(o.Points[1], c.Points[1], true)) && o.Comme(c)
                                : Suit(o.Points[0], c.Points[0], false) && o.Comme(c) || o.VolumeSuit(c, default) || connus.Any(e => o.VolumeSuit(c, e)))).ToList(), c);
                if (trouves.Count != 1) return false;
                if (trouves[0].Libre) Lier(trouves[0], c, true); // sinon, un tube coupé en deux : l'original est déjà remplacé par l'autre morceau
                return true;
            });
            foreach (var c in restantes)
            {
                var doutes = (c.Droit ? possibles[c].Where(o => o.Libre && o.Ecart(c) <= Portee) : Candidats(c, Portee / 2)).ToList();
                if (c.Droit && doutes.Count == 0) doutes = Preferer(parCategorie[c.Objet.Categorie].Where(o => o.Libre && o.Taille == c.Taille && o.Droit && Longe(o, c)).ToList(), c);
                foreach (var o in doutes) Lier(o, c, false);
                if (doutes.Count == 0) resultat.SansOriginal.Add(c.Objet);
            }

            var isolees = new HashSet<ElementId>(copies.Select(c => c.Element).OfType<InsulationLiningBase>().Select(i => i.HostElementId));
            var hotes = originaux.Where(o => o.Copie != null).ToDictionary(o => o.Element.Id);
            foreach (var o in originaux)
            {
                if (o.Element is not InsulationLiningBase i || !hotes.TryGetValue(i.HostElementId, out var hote)) continue;
                (o.Copie, o.CopieSure) = (hote.Copie, hote.CopieSure && isolees.Contains(hote.Copie!.Element.Id));
                if (o.CopieSure && bouges.Contains(hote)) bouges.Add(o);
            }
            resultat.Liens.AddRange(originaux.Where(o => o.Copie != null && o.Element is not InsulationLiningBase).Select(o => (o, Lire(o)!.Ecart(Lire(o.Copie!)!))));
            resultat.Remplaces += originaux.Count(o => o.CopieSure);
            resultat.Deplaces += bouges.Count;
            resultat.Incertains += originaux.Count(o => o.Copie != null && !o.CopieSure);
        }
    }
}
