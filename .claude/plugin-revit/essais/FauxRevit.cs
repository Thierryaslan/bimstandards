// Imitation minimale de l'API Revit. Elle vérifie notre logique, pas le comportement de Revit : seul un essai dans Revit le fait.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Autodesk.Revit.DB
{
    public class XYZ(double x, double y, double z) { public double X = x, Y = y, Z = z; }
    public record ElementId(long Value);
    public enum BuiltInCategory { OST_Walls, OST_Floors, OST_StructuralFoundation, OST_Roofs, OST_GenericModel }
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
    public class Solid : GeometryObject { public double Volume = 1; public List<Face> Faces = []; public List<Edge> Edges = []; }
    public class Edge(params XYZ[] points) { public IList<XYZ> Tessellate() => points; }
    public class GeometryInstance : GeometryObject { public GeometryElement Contenu = []; public GeometryElement GetInstanceGeometry() => Contenu; }
    public class Element
    {
        public ElementId Id = new(0), LevelId = new(-1);
        public string Name = "";
        public Category? Category;
        public BuiltInCategory Type;
        public Func<GeometryElement?> Forme = () => null;
        public GeometryElement? get_Geometry(Options o) => Forme();
        public List<Parameter> Parameters = [];
    }
    public enum StorageType { Integer, String }
    public record ForgeTypeId(string Nom);
    public static class SpecTypeId { public static class Boolean { public static ForgeTypeId YesNo = new("yesno"); } }
    public class Definition(string nom, string genre) { public string Name = nom; public ForgeTypeId GetDataType() => new(genre); }
    public class Parameter(string nom, object? valeur, string genre = "yesno")
    {
        public Definition Definition = new(nom, genre);
        public bool HasValue => valeur != null;
        public StorageType StorageType => valeur is string ? StorageType.String : StorageType.Integer;
        public int AsInteger() => (int)valeur!;
        public string AsString() => (string)valeur!;
    }
    public class Transform { public XYZ BasisX = new(1, 0, 0), BasisY = new(0, 1, 0), BasisZ = new(0, 0, 1); }
    public class FamilySymbol { public string FamilyName = ""; }
    public class FamilyInstance : Element { public FamilySymbol Symbol = new(); public Transform Repere = new(); public Transform GetTransform() => Repere; }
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
        Type? classe;
        public FilteredElementCollector OfClass(Type t) { classe = t; return this; }
        public FilteredElementCollector OfCategory(BuiltInCategory c) { categorie = c; return this; }
        public FilteredElementCollector WhereElementIsNotElementType() => this;
        public IList<Element> ToElements() => doc.Elements.Where(e => (classe != null ? classe.IsInstanceOfType(e) : e is not Level && e.Type == categorie) && (ids == null || ids.Contains(e.Id))).ToList();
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
