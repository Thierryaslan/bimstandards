using System;
using System.Collections.Generic;
using System.Linq;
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
        const double Pareil = 0.002, Portee = 2, Proche = 0.5, Voisinage = 10; // mètres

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
            public readonly string Type = Decrire(objet), Systeme = LireSysteme(objet);
            public bool Libre => Objet.Copie == null;

            static string LireSysteme(Objet o) => string.Join("", new[] { BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM, BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM }
                .Select(p => o.Element.get_Parameter(p)?.AsElementId() is { } id ? o.Maquette.Doc.GetElement(id)?.Name : ""));

            static string Decrire(Objet o)
            {
                var e = o.Element;
                var type = o.Maquette.Doc.GetElement(e.GetTypeId()) as ElementType;
                return string.Join("|", Tailles.Select(t => e.get_Parameter(t) is { HasValue: true } p ? Math.Round(p.AsDouble() * Lecture.Pied * 1000).ToString() : "").Prepend(type?.Name).Prepend(type?.FamilyName));
            }

            public bool Droit => Points.Length == 2;
            public bool Comme(Trace autre) => Points.Length == autre.Points.Length && Type == autre.Type;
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
                var pareils = ici.Where(o => o.Systeme == c.Systeme).ToList(); // l'aller et le retour côte à côte
                return pareils.Count > 0 ? pareils : ici;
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
            // Déplacé comme son voisin, ou rallongé : une extrémité n'a pas bougé, ou a suivi le voisin.
            restantes.RemoveAll(c =>
            {
                var connus = deplacements.Where(d => (d.Ou - c.Points[0]).Norme <= Voisinage).Select(d => d.Ecart).ToList();
                bool Suit(P o, P q, bool surPlace) => surPlace && (o - q).Norme <= Pareil || connus.Any(e => (o + e - q).Norme <= Pareil);
                var trouves = parCategorie[c.Objet.Categorie].Where(o => (o.Libre || o.Droit) && o.Comme(c)
                    && (c.Droit ? o.MemeDirection(c) && (Suit(o.Points[0], c.Points[0], true) || Suit(o.Points[1], c.Points[1], true)) : Suit(o.Points[0], c.Points[0], false))).ToList();
                if (trouves.Count != 1) return false;
                if (trouves[0].Libre) Lier(trouves[0], c, true); // sinon, un tube coupé en deux : l'original est déjà remplacé par l'autre morceau
                return true;
            });
            foreach (var c in restantes)
                foreach (var o in (c.Droit ? possibles[c].Where(o => o.Libre && o.Ecart(c) <= Portee) : Candidats(c, Portee / 2)).ToList()) Lier(o, c, false);

            var isolees = new HashSet<ElementId>(copies.Select(c => c.Element).OfType<InsulationLiningBase>().Select(i => i.HostElementId));
            var hotes = originaux.Where(o => o.Copie != null).ToDictionary(o => o.Element.Id);
            foreach (var o in originaux)
            {
                if (o.Element is not InsulationLiningBase i || !hotes.TryGetValue(i.HostElementId, out var hote)) continue;
                (o.Copie, o.CopieSure) = (hote.Copie, hote.CopieSure && isolees.Contains(hote.Copie!.Element.Id));
                if (o.CopieSure && bouges.Contains(hote)) bouges.Add(o);
            }
            resultat.Remplaces += originaux.Count(o => o.CopieSure);
            resultat.Deplaces += bouges.Count;
            resultat.Incertains += originaux.Count(o => o.Copie != null && !o.CopieSure);
        }
    }
}
