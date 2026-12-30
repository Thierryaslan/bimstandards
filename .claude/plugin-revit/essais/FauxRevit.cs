// Imitation minimale de l'API Revit. Elle vérifie notre logique, pas le comportement de Revit : seul un essai dans Revit le fait.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Autodesk.Revit.DB
{
    public class XYZ(double x, double y, double z)
    {
        public double X = x, Y = y, Z = z;
        public static XYZ operator +(XYZ a, XYZ b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static XYZ operator *(XYZ a, double k) => new(a.X * k, a.Y * k, a.Z * k);
    }
    public record ElementId(long Value);
    public enum BuiltInCategory
    {
        OST_Walls, OST_Floors, OST_StructuralFoundation, OST_Roofs, OST_GenericModel, OST_Ceilings, OST_StructuralFraming, OST_StructuralColumns, OST_Columns,
        OST_DuctCurves, OST_DuctFitting, OST_DuctAccessory, OST_DuctTerminal, OST_FlexDuctCurves, OST_DuctInsulations, OST_PipeCurves, OST_PipeFitting, OST_PipeAccessory,
        OST_FlexPipeCurves, OST_PipeInsulations, OST_MechanicalEquipment, OST_PlumbingFixtures, OST_Sprinklers, OST_CableTray, OST_CableTrayFitting, OST_Conduit,
        OST_ConduitFitting, OST_ElectricalEquipment, OST_ElectricalFixtures, OST_LightingFixtures, OST_LightingDevices, OST_DataDevices, OST_CommunicationDevices,
        OST_FireAlarmDevices, OST_SecurityDevices, OST_NurseCallDevices, OST_TelephoneDevices, OST_FabricationDuctwork, OST_FabricationPipework, OST_FabricationContainment,
        OST_FabricationHangers, OST_SpecialityEquipment, OST_Stairs, OST_StairsRailing, OST_Ramps, OST_Doors, OST_Windows, OST_CurtainWallPanels, OST_CurtainWallMullions,
        OST_Casework, OST_Furniture, OST_StructConnections, OST_LightingFixtureSource, INVALID
    }
    public enum BuiltInParameter
    {
        RBS_DUCT_SYSTEM_TYPE_PARAM, RBS_PIPING_SYSTEM_TYPE_PARAM, RBS_CURVE_DIAMETER_PARAM, RBS_CURVE_WIDTH_PARAM, RBS_CURVE_HEIGHT_PARAM, RBS_PIPE_DIAMETER_PARAM,
        RBS_CABLETRAY_WIDTH_PARAM, RBS_CABLETRAY_HEIGHT_PARAM, RBS_CONDUIT_DIAMETER_PARAM, RBS_CALCULATED_SIZE
    }
    public class Location { }
    public class LocationCurve(Curve c) : Location { public Curve Curve = c; }
    public class LocationPoint(XYZ p) : Location { public XYZ Point = p; }
    public enum ViewDetailLevel { Fine }
    public class Options { public ViewDetailLevel DetailLevel; }
    public class Category { public string Name = ""; public ElementId Id = new(0); public Category? Parent; }
    public class GraphicsStyle : Element { public Category? GraphicsStyleCategory; }
    public class Curve(params XYZ[] points) { public IList<XYZ> Tessellate() => points; public XYZ GetEndPoint(int i) => points[i]; public bool IsBound = true; }
    public class Line(XYZ a, XYZ b) : Curve(a, b) { }
    public class CurveLoop(IEnumerable<Curve> c) : List<Curve>(c) { }
    public class Face : GeometryObject { public double Area; public Mesh? Maille; public Mesh? Triangulate(double detail) => Maille; }
    public class CylindricalFace : Face { }
    public class PlanarFace : Face
    {
        public XYZ FaceNormal = new(0, 0, 1);
        public IList<CurveLoop> Boucles = [];
        public IList<CurveLoop> GetEdgesAsCurveLoops() => Boucles;
    }
    public class GeometryObject { public ElementId GraphicsStyleId = new(-1); }
    public class GeometryElement : List<GeometryObject> { }
    public class Solid : GeometryObject { public double Volume = 1; public List<Face> Faces = []; public List<Edge> Edges = []; public Mesh? Decoupe; public bool Illisible; }
    public class MeshTriangle(int a, int b, int c) { public uint get_Index(int i) => (uint)(i == 0 ? a : i == 1 ? b : c); }
    public class Mesh(XYZ[] sommets, int[] indices) : GeometryObject
    {
        public IList<XYZ> Vertices => sommets;
        public int NumTriangles => indices.Length / 3;
        public MeshTriangle get_Triangle(int i) => new(indices[3 * i], indices[3 * i + 1], indices[3 * i + 2]);
    }
    public class SolidOrShellTessellationControls : IDisposable { public double Accuracy; public void Dispose() { } }
    public class TriangleInShellComponent(Mesh m, int i) { public int VertexIndex0 => (int)m.get_Triangle(i).get_Index(0); public int VertexIndex1 => (int)m.get_Triangle(i).get_Index(1); public int VertexIndex2 => (int)m.get_Triangle(i).get_Index(2); }
    public class TriangulatedShellComponent(Mesh m) { public int VertexCount => m.Vertices.Count; public int TriangleCount => m.NumTriangles; public XYZ GetVertex(int i) => m.Vertices[i]; public TriangleInShellComponent GetTriangle(int i) => new(m, i); }
    public class TriangulatedSolidOrShell(Mesh m) { public int ShellComponentCount => 1; public TriangulatedShellComponent GetShellComponent(int i) => new(m); }
    public static class SolidUtils { public static TriangulatedSolidOrShell TessellateSolidOrShell(Solid s, SolidOrShellTessellationControls c) => s.Illisible || s.Decoupe == null ? throw new Exceptions.ApplicationException() : new(s.Decoupe); }
    public class Edge(params XYZ[] points) { public IList<XYZ> Tessellate() => points; }
    public class GeometryInstance : GeometryObject { public GeometryElement Contenu = []; public GeometryElement GetInstanceGeometry() => Contenu; }
    public class Element
    {
        public ElementId Id = new(0), LevelId = new(-1), DemolishedPhaseId = new(-1), TypeId = new(-1);
        public DesignOption? DesignOption;
        public WorksetId WorksetId = new(0);
        public Document Document = null!;
        public ElementId GetTypeId() => TypeId;
        public Dictionary<BuiltInParameter, Parameter> Reglages = [];
        public Parameter? get_Parameter(BuiltInParameter p) => Reglages.TryGetValue(p, out var v) ? v : null;
        public BoundingBoxXYZ? get_BoundingBox(View? v)
        {
            var points = (Forme() ?? []).OfType<Solid>().SelectMany(s => (s.Decoupe ?? s.Faces.Select(f => f.Maille).FirstOrDefault(m => m != null))?.Vertices ?? []).ToList();
            return points.Count == 0 ? null : new() { Min = new(points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z)), Max = new(points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z)) };
        }
        public string Name = "";
        public Location? Location;
        public Category? Category;
        public BuiltInCategory Type;
        public Func<GeometryElement?> Forme = () => null;
        public GeometryElement? get_Geometry(Options o) => Forme();
        public List<Parameter> Parameters = [];
    }
    public class View { }
    public class BoundingBoxXYZ { public XYZ Min = new(0, 0, 0), Max = new(0, 0, 0); }
    public class DesignOption { public bool IsPrimary; }
    public class ElementType : Element { public string FamilyName = ""; }
    public enum MEPSystemClassification { UndefinedSystemClassification, SupplyAir, SupplyHydronic, ReturnHydronic, Sanitary, DomesticColdWater, FireProtectWet, FireProtectDry, FireProtectPreaction, FireProtectOther }
    public class MEPSystemType : ElementType { public ElementId MaterialId = new(-1); public string Abbreviation = ""; public MEPSystemClassification SystemClassification; }
    public class ConnectorSet : List<Connector> { }
    public class Connector { public Element? Owner; public ConnectorSet AllRefs = []; }
    public class ConnectorManager { public ConnectorSet Connectors = []; }
    public class MEPModel { public ConnectorManager? ConnectorManager; }
    public class MEPCurve : Element { public ConnectorManager? ConnectorManager; }
    public class InsulationLiningBase : MEPCurve { public ElementId HostElementId = new(-1); }
    public class DirectShape : Element { public string ApplicationId = ""; }
    public record WorksetId(int IntegerValue);
    public enum WorksetKind { UserWorkset }
    public class Workset(int id, string nom) { public WorksetId Id = new(id); public string Name = nom; }
    public class FilteredWorksetCollector(Document doc) { public FilteredWorksetCollector OfKind(WorksetKind k) => this; public IList<Workset> ToWorksets() => doc.Worksets; }
    public class Grid : Element { public Curve Curve = new(); }
    public class RevitLinkInstance : Element { public Document? Lien; public Transform Position = new(); public Document? GetLinkDocument() => Lien; public Transform GetTotalTransform() => Position; }
    public class Application { public string VersionNumber = "2024"; }
    public class ElementMulticategoryFilter(ICollection<BuiltInCategory> c) { public ICollection<BuiltInCategory> Categories = c; }
    public class BoundingBoxContainsPointFilter(XYZ p, double tolerance) { public XYZ Point = p; public double Tolerance = tolerance; }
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
        public ElementId? AsElementId() => valeur as ElementId;
        public string AsString() => (string)valeur!;
        public double AsDouble() => (double)valeur!;
    }
    public class Transform { public XYZ BasisX = new(1, 0, 0), BasisY = new(0, 1, 0), BasisZ = new(0, 0, 1), Origin = new(0, 0, 0); public XYZ OfPoint(XYZ p) => Origin + BasisX * p.X + BasisY * p.Y + BasisZ * p.Z; }
    public class FamilySymbol { public string FamilyName = ""; }
    public class FamilyInstance : Element { public FamilySymbol Symbol = new(); public Element? SuperComponent; public MEPModel? MEPModel; public Transform Repere = new(); public Transform GetTransform() => Repere; }
    public class Level : Element { public double ProjectElevation; }
    public class ProjectPosition { public double EastWest, NorthSouth, Elevation; }
    public class ProjectLocation { public Func<XYZ, ProjectPosition> Calcul = _ => new(); public ProjectPosition GetProjectPosition(XYZ p) => Calcul(p); }
    public class BasePoint { public XYZ Position = new(0, 0, 0); public static BasePoint GetProjectBasePoint(Document d) => new(); }
    public class Document
    {
        public string Title = "";
        public Application Application = new();
        public List<Element> Elements = [];
        public List<Workset> Worksets = [];
        public bool IsWorkshared => Worksets.Count > 0;
        public ProjectLocation ActiveProjectLocation = new();
        public Element? GetElement(ElementId id) { var e = Elements.Find(e => e.Id == id); if (e != null) e.Document = this; return e; }
    }
    public class FilteredElementCollector(Document doc, ICollection<ElementId>? ids = null)
    {
        ICollection<BuiltInCategory> categories = [];
        Type? classe;
        public FilteredElementCollector OfClass(Type t) { classe = t; return this; }
        public FilteredElementCollector OfCategory(BuiltInCategory c) { categories = [c]; return this; }
        public FilteredElementCollector WherePasses(ElementMulticategoryFilter f) { categories = f.Categories; return this; }
        XYZ? point;
        public FilteredElementCollector WherePasses(BoundingBoxContainsPointFilter f) { point = f.Point; return this; }
        public FilteredElementCollector WhereElementIsNotElementType() => this;
        public IList<Element> ToElements() => doc.Elements.Select(e => { e.Document = doc; return e; }).Where(e => (classe != null ? classe.IsInstanceOfType(e) : e is not (Level or Grid or ElementType or RevitLinkInstance) && (categories.Count == 0 || categories.Contains(e.Type))) && (ids == null || ids.Contains(e.Id)) && (point == null || e.get_BoundingBox(null) is { } b && point.X >= b.Min.X && point.X <= b.Max.X && point.Y >= b.Min.Y && point.Y <= b.Max.Y && point.Z >= b.Min.Z && point.Z <= b.Max.Z)).ToList();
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
