using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

namespace SyntheseTrous
{
    /// <summary>Un objet « réservation » posé dans la maquette. Tant qu'il ne coupe pas la paroi, il n'y a pas de trou.</summary>
    public sealed class Reservation
    {
        public long Id;
        public string Famille = "", Type = "", Niveau = "";
        public double? AltitudeNiveau;
        public bool Rond;
        public P Centre;
        public P[] Axes = [];           // les trois demi-côtés de sa boîte
        public List<string> Cases = []; // cases cochées et statut, par exemple Reservation_Validée
        public bool? Percee;            // null : il n'est dans aucune paroi lue
        public long? Paroi;
        public P? Traverse;             // direction de la paroi traversée

        public double Bas => Centre.Z - Axes.Sum(a => Math.Abs(a.Z));
        public string Forme => Rond ? "rond" : "rectangulaire";

        /// <summary>Largeur et hauteur vues dans l'axe du passage, en mm.</summary>
        public (int Largeur, int Hauteur) Section
        {
            get
            {
                var a = Axes.OrderBy(v => v.Norme).ToArray();
                int profondeur;
                if (Rond) profondeur = a[1].Norme - a[0].Norme < a[2].Norme - a[1].Norme ? 2 : 0; // les deux côtés égaux sont le diamètre
                else if (Traverse is { } n) profondeur = Array.IndexOf(a, a.OrderByDescending(v => Math.Abs(v.Unitaire.Scalaire(n))).First());
                else profondeur = 0;
                var reste = a.Where((_, i) => i != profondeur).OrderBy(v => Math.Abs(v.Unitaire.Z)).ToArray(); // la plus verticale est la hauteur
                int l = (int)Math.Round(reste[0].Norme * 2000), h = (int)Math.Round(reste[1].Norme * 2000);
                return Math.Abs(reste[1].Unitaire.Z) < 0.7 && h > l ? (h, l) : (l, h);
            }
        }
        public string Dimensions => Rond ? $"Ø{Section.Largeur}" : $"{Section.Largeur} x {Section.Hauteur}";
        public string Situation => Percee switch { true => "réservation percée", false => "réservation pas percée", _ => "réservation hors paroi" };
    }

    public static class Reservations
    {
        static readonly Regex Nom = new(@"r[ée]serv|(^|[^a-z])rsv([^a-z]|$)|percement", RegexOptions.IgnoreCase);

        public static List<Reservation> Lire(Document doc, Options options)
        {
            var liste = new List<Reservation>();
            foreach (var objet in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).ToElements().OfType<FamilyInstance>())
            {
                var famille = objet.Symbol?.FamilyName ?? "";
                if (!Nom.IsMatch(famille) && !Nom.IsMatch(objet.Name)) continue;
                var solide = Solides(objet.get_Geometry(options)).OrderByDescending(s => s.Volume).FirstOrDefault();
                if (solide == null) continue; // une étiquette ou un symbole
                var points = new List<P>();
                foreach (Edge arete in solide.Edges) points.AddRange(arete.Tessellate().Select(Lecture.EnMetres));
                if (points.Count == 0) continue;

                var t = objet.GetTransform();
                var centre = new P();
                var axes = new List<P>();
                foreach (var b in new[] { t.BasisX, t.BasisY, t.BasisZ })
                {
                    var axe = new P(b.X, b.Y, b.Z).Unitaire;
                    double min = points.Min(p => p.Scalaire(axe)), max = points.Max(p => p.Scalaire(axe));
                    centre += axe * ((min + max) / 2);
                    axes.Add(axe * ((max - min) / 2));
                }
                var niveau = doc.GetElement(objet.LevelId) as Level;
                liste.Add(new Reservation
                {
                    Id = Lecture.Numero(objet.Id), Famille = famille, Type = objet.Name, Niveau = niveau?.Name ?? "",
                    AltitudeNiveau = niveau?.ProjectElevation * Lecture.Pied, Centre = centre, Axes = axes.ToArray(),
                    Rond = solide.Faces.OfType<Autodesk.Revit.DB.Face>().Any(f => f is CylindricalFace), Cases = Cases(objet),
                });
            }
            return liste;
        }

        static IEnumerable<Solid> Solides(GeometryElement? geometrie)
        {
            foreach (var objet in geometrie ?? Enumerable.Empty<GeometryObject>())
            {
                if (objet is Solid { Volume: > 0 } solide) yield return solide;
                if (objet is GeometryInstance instance)
                    foreach (var s in Solides(instance.GetInstanceGeometry())) yield return s;
            }
        }

        static List<string> Cases(Element objet)
        {
            var cases = new List<string>();
            foreach (Parameter p in objet.Parameters)
            {
                var nom = p.Definition?.Name ?? "";
                if (!p.HasValue || !Nom.IsMatch(nom)) continue;
                if (p.StorageType == StorageType.Integer && p.AsInteger() == 1 && p.Definition!.GetDataType().Equals(SpecTypeId.Boolean.YesNo))
                    cases.Add(nom);
                else if (p.StorageType == StorageType.String && nom.IndexOf("statut", StringComparison.OrdinalIgnoreCase) >= 0
                         && !string.IsNullOrWhiteSpace(p.AsString()))
                    cases.Add($"{nom} : {p.AsString().Trim()}");
            }
            cases.Sort(StringComparer.Ordinal);
            return cases;
        }

        /// <summary>Cherche la paroi de chaque réservation, et si elle y est percée.</summary>
        public static void Situer(List<Reservation> reservations, List<Paroi> parois)
        {
            var bords = parois.SelectMany(p => p.Bords.Select(b => (Paroi: p, Bord: b, Normale: Geometrie.Normale(b),
                Min: new P(b.Min(q => q.X), b.Min(q => q.Y), b.Min(q => q.Z)), Max: new P(b.Max(q => q.X), b.Max(q => q.Y), b.Max(q => q.Z))))).ToList();
            foreach (var r in reservations)
            {
                var c = r.Centre;
                var traversees = bords.Where(x =>
                {
                    var portee = r.Axes.Sum(a => Math.Abs(a.Scalaire(x.Normale))) + 0.05;
                    return c.X > x.Min.X - portee && c.X < x.Max.X + portee && c.Y > x.Min.Y - portee && c.Y < x.Max.Y + portee
                        && c.Z > x.Min.Z - portee && c.Z < x.Max.Z + portee
                        && Math.Abs((c - x.Bord[0]).Scalaire(x.Normale)) <= portee && Geometrie.Dedans(c, x.Bord, x.Normale);
                }).Select(x => (x.Paroi, x.Normale, Percee: x.Paroi.Trous.Any(t => Geometrie.Dedans(c, t.Contour, x.Normale))))
                  .OrderBy(x => x.Percee).ToList(); // celle qui n'est pas percée d'abord
                if (traversees.Count == 0) continue;
                r.Percee = traversees[0].Percee;
                r.Paroi = traversees[0].Paroi.Id;
                r.Traverse = traversees[0].Normale;
            }
        }
    }
}
