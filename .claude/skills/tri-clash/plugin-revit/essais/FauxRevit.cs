// Imitation minimale de l'API Revit. Elle vérifie notre logique, pas le comportement de Revit : seul un essai dans Revit le fait.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Autodesk.Revit.DB
{
    public class XYZ(double x, double y, double z) { public double X = x, Y = y, Z = z; }
    public record ElementId(long Value);
    public enum BuiltInCategory { OST_Walls, OST_Floors, OST_StructuralFoundation, OST_Roofs }
    public class Options { }
    public class Category { public string Name = ""; }
    public class Curve(params XYZ[] points) { public IList<XYZ> Tessellate() => points; }
    public class CurveLoop(IEnumerable<Curve> c) : List<Curve>(c) { }
    public class Face { public double Area; }
    public class CylindricalFace : Face { }
    public class PlanarFace : Face
    {
        public XYZ FaceNormal = new(0, 0, 1);
        public IList<CurveLoop> Boucles = [];
        public IList<CurveLoop> GetEdgesAsCurveLoops() => Boucles;
    }
    public class GeometryObject { }
    public class GeometryElement : List<GeometryObject> { }
    public class Solid : GeometryObject { public double Volume = 1; public List<Face> Faces = []; }
    public class GeometryInstance : GeometryObject { public GeometryElement Contenu = []; public GeometryElement GetInstanceGeometry() => Contenu; }
    public class Element
    {
        public ElementId Id = new(0), LevelId = new(-1);
        public string Name = "";
        public Category? Category;
        public BuiltInCategory Type;
        public Func<GeometryElement?> Forme = () => null;
        public GeometryElement? get_Geometry(Options o) => Forme();
    }
    public class Level : Element { public double ProjectElevation; }
    public class ProjectPosition { public double EastWest, NorthSouth, Elevation; }
    public class ProjectLocation { public Func<XYZ, ProjectPosition> Calcul = _ => new(); public ProjectPosition GetProjectPosition(XYZ p) => Calcul(p); }
    public class BasePoint { public XYZ Position = new(0, 0, 0); public static BasePoint GetProjectBasePoint(Document d) => new(); }
    public class Document
    {
        public List<Element> Elements = [];
        public ProjectLocation ActiveProjectLocation = new();
        public Element? GetElement(ElementId id) => Elements.Find(e => e.Id == id);
    }
    public class FilteredElementCollector(Document doc, ICollection<ElementId>? ids = null)
    {
        BuiltInCategory categorie;
        public FilteredElementCollector OfCategory(BuiltInCategory c) { categorie = c; return this; }
        public FilteredElementCollector WhereElementIsNotElementType() => this;
        public IList<Element> ToElements() => doc.Elements.Where(e => e is not Level && e.Type == categorie && (ids == null || ids.Contains(e.Id))).ToList();
    }
}

namespace Autodesk.Revit.Exceptions
{
    public class ApplicationException : Exception { }
    public class ArgumentException : ApplicationException { }
}

namespace Autodesk.Revit.UI
{
    public class RibbonPanel { public string Name = ""; }
    public class UIApplication
    {
        public readonly Dictionary<string, List<RibbonPanel>> Onglets = [];
        public readonly List<string> OngletsDeRevit = ["Architecture"];
        public void CreateRibbonTab(string nom)
        {
            if (OngletsDeRevit.Contains(nom) || !Onglets.TryAdd(nom, [])) throw new Exceptions.ArgumentException();
        }
        public List<RibbonPanel> GetRibbonPanels(string onglet) => Onglets.TryGetValue(onglet, out var p) ? p : throw new Exceptions.ArgumentException();
        public List<RibbonPanel> GetRibbonPanels() { Onglets.TryAdd("Compléments", []); return Onglets["Compléments"]; }
        public RibbonPanel CreateRibbonPanel(string onglet, string nom) { var p = new RibbonPanel { Name = nom }; GetRibbonPanels(onglet).Add(p); return p; }
        public RibbonPanel CreateRibbonPanel(string nom) { GetRibbonPanels(); return CreateRibbonPanel("Compléments", nom); }
    }
}
