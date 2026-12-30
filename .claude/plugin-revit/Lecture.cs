using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SyntheseTrous
{
    public sealed class Paroi
    {
        public long Id;
        public string Categorie = "", Type = "", Niveau = "";
        public double? AltitudeNiveau;
        public string? NonLu; // pourquoi elle n'a pas pu être contrôlée
        public List<List<P>> Bords = [];
        public List<Trou> Trous = [];
    }

    /// <summary>Origine, axe X et axe Y de la maquette, exprimés dans un autre système de coordonnées.</summary>
    public sealed class Repere(P origine, P x, P y)
    {
        public readonly P Origine = origine, X = x, Y = y;
        public P Placer(P p) => Origine + X * p.X + Y * p.Y + new P(0, 0, p.Z);
        /// <summary>L'inverse de Placer.</summary>
        public P Retrouver(P q) { var d = q - Origine; return new P(d.Scalaire(X), d.Scalaire(Y), d.Z); }
    }

    /// <summary>Lit la maquette. Ne la modifie jamais.</summary>
    public static class Lecture
    {
        public const double Pied = 0.3048; // Revit compte en pieds, quelle que soit l'unité affichée

        static readonly BuiltInCategory[] Categories =
        [
            BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Roofs,
        ];

        public static bool EstParoi(BuiltInCategory c) => Categories.Contains(c);

        public static P EnMetres(XYZ p) => new(p.X * Pied, p.Y * Pied, p.Z * Pied);

        public static long Numero(ElementId id) =>
#if REVIT2023
            id.IntegerValue;
#else
            id.Value;
#endif

        public static ElementId Id(long numero) =>
#if REVIT2023
            new((int)numero);
#else
            new(numero);
#endif

        public static List<Element> Chercher(Document doc, ICollection<ElementId>? parmi = null) =>
            Categories.SelectMany(c => (parmi == null ? new FilteredElementCollector(doc) : new FilteredElementCollector(doc, parmi))
                .OfCategory(c).WhereElementIsNotElementType().ToElements()).ToList();

        /// <summary>Navisworks peut utiliser les coordonnées partagées ou celles du projet : tri-clash trouvera lesquelles.</summary>
        public static Dictionary<string, Repere> Reperes(Document doc)
        {
            const double portee = 100;
            P Partage(double x, double y)
            {
                var p = doc.ActiveProjectLocation.GetProjectPosition(new XYZ(x, y, 0));
                return new P(p.EastWest * Pied, p.NorthSouth * Pied, p.Elevation * Pied);
            }
            var o = Partage(0, 0);
            P Axe(P p) => (p - o) * (1 / (portee * Pied));
            P droitX = new(1, 0, 0), droitY = new(0, 1, 0);
            return new Dictionary<string, Repere>
            {
                ["partage"] = new(o, Axe(Partage(portee, 0)), Axe(Partage(0, portee))),
                ["interne"] = new(new P(), droitX, droitY),
                ["point de base"] = new(EnMetres(BasePoint.GetProjectBasePoint(doc).Position) * -1, droitX, droitY),
            };
        }

        /// <summary>Renvoie null pour un élément sans volume (mur-rideau, mur empilé).</summary>
        public static Paroi? Lire(Document doc, Element element, Options options)
        {
            var niveau = doc.GetElement(element.LevelId) as Level;
            var paroi = new Paroi
            {
                Id = Numero(element.Id), Categorie = element.Category?.Name ?? "", Type = element.Name,
                Niveau = niveau?.Name ?? "", AltitudeNiveau = niveau?.ProjectElevation * Pied,
            };
            try
            {
                var faces = new List<Face>();
                double courbe = 0;
                Parcourir(element.get_Geometry(options), faces, ref courbe);
                if (faces.Count == 0 && courbe == 0) return null;
                if (faces.Count == 0 || courbe > faces.Max(f => f.Aire)) paroi.NonLu = "paroi courbe";
                else (paroi.Bords, paroi.Trous) = Geometrie.Decrire(faces);
            }
            catch (Exception e) // une paroi illisible ne doit pas arrêter les autres, mais elle est signalée
            {
                paroi.NonLu = $"forme illisible ({e.Message})";
            }
            return paroi;
        }

        static void Parcourir(GeometryElement? geometrie, List<Face> faces, ref double courbe)
        {
            if (geometrie == null) return;
            foreach (var objet in geometrie)
            {
                if (objet is GeometryInstance instance) Parcourir(instance.GetInstanceGeometry(), faces, ref courbe);
                if (objet is not Solid { Volume: > 0 } solide) continue;
                foreach (Autodesk.Revit.DB.Face face in solide.Faces)
                {
                    var aire = face.Area * Pied * Pied;
                    if (face is PlanarFace plane)
                    {
                        var n = plane.FaceNormal;
                        faces.Add(new Face { Normale = new P(n.X, n.Y, n.Z), Aire = aire,
                                             Contours = plane.GetEdgesAsCurveLoops().Select(Points).ToList() });
                    }
                    else courbe = Math.Max(courbe, aire);
                }
            }
        }

        static List<P> Points(CurveLoop boucle)
        {
            var points = new List<P>();
            foreach (var courbe in boucle)
            {
                var morceau = courbe.Tessellate();
                points.AddRange(morceau.Take(morceau.Count - 1).Select(EnMetres)); // le dernier est le premier de la suivante
            }
            return points;
        }
    }
}
