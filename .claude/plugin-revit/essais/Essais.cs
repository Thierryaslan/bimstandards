using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SyntheseTrous;

const double Pied = Lecture.Pied;
CultureInfo.CurrentCulture = new CultureInfo("fr-FR"); // Windows en français : la virgule ne doit pas casser le .json
var erreurs = 0;
void Verifier(string quoi, object? obtenu, object? attendu)
{
    var ok = Equals(obtenu, attendu);
    if (!ok) erreurs++;
    Console.WriteLine($"{(ok ? "ok    " : "ERREUR")} {quoi}" + (ok ? "" : $"\n   obtenu  {obtenu}\n   attendu {attendu}"));
}

// --- fausse maquette : un voile percé, un voile plein, une dalle avec trémie, une paroi courbe, une illisible, un mur-rideau
List<(double U, double V)> Rectangle(double u, double v, double l, double h) => [(u, v), (u + l, v), (u + l, v + h), (u, v + h)];
List<(double U, double V)> Cercle(double u, double v, double r) =>
    Enumerable.Range(0, 24).Select(i => (u + r * Math.Cos(Math.PI * i / 12), v + r * Math.Sin(Math.PI * i / 12))).ToList();
Solid Plaque(List<(double U, double V)> contour, List<(double U, double V)>[] trous, List<(double U, double V)>[] borgnes,
             double epaisseur, Func<double, double, double, P> placer)
{
    var n = placer(0, 0, 1) - placer(0, 0, 0);
    CurveLoop Boucle(IEnumerable<P> points)
    {
        var p = points.Select(q => new XYZ(q.X / Pied, q.Y / Pied, q.Z / Pied)).ToList();
        return new CurveLoop(p.Select((q, i) => new Curve(q, p[(i + 1) % p.Count])));
    }
    PlanarFace Grande(double w, double sens, IEnumerable<List<(double U, double V)>> interieurs) => new()
    {
        FaceNormal = new XYZ(sens * n.X, sens * n.Y, sens * n.Z),
        Area = (contour.Max(p => p.U) - contour.Min(p => p.U)) * (contour.Max(p => p.V) - contour.Min(p => p.V)) / Pied / Pied,
        Boucles = interieurs.Append(contour).Select(c => Boucle(c.Select(p => placer(p.U, p.V, w)))).ToList(), // ordre quelconque
    };
    P a = placer(contour[0].U, contour[0].V, 0), b = placer(contour[1].U, contour[1].V, 0);
    var chant = n.Vectoriel((b - a).Unitaire);
    return new Solid { Faces = [
        new PlanarFace { FaceNormal = new XYZ(chant.X, chant.Y, chant.Z), Area = (b - a).Norme * epaisseur / Pied / Pied,
                         Boucles = [Boucle([a, b, b + n * epaisseur, a + n * epaisseur])] },
        new CylindricalFace { Area = 0.1 }, Grande(0, -1, trous), Grande(epaisseur, 1, trous.Concat(borgnes))] };
}
P Mur(double u, double v, double w) => new(u, w, v);
Element Creer(long id, string nom, BuiltInCategory type, Func<GeometryElement?> forme, long niveau = 1) => new()
    { Id = new(id), Name = nom, Type = type, Category = new() { Name = type == BuiltInCategory.OST_Walls ? "Murs" : "Sols" }, LevelId = new(niveau), Forme = forme };

double c30 = Math.Cos(0.5), s30 = Math.Sin(0.5);
var doc = new Document { Elements = [
    new Level { Id = new(1), Name = "RDC" },
    Creer(101, "Voile \"20\"", BuiltInCategory.OST_Walls, () => [Plaque(Rectangle(0, 0, 8, 4), [Rectangle(1, 2.6, 0.8, 0.5), Cercle(5, 3, 0.1)], [Rectangle(6.5, 1, 0.3, 0.3)], 0.2, Mur)]),
    Creer(102, "Voile 20", BuiltInCategory.OST_Walls, () => [Plaque(Rectangle(0, 0, 5, 4), [], [], 0.2, (u, v, w) => Mur(u, v, w + 3))]),
    Creer(103, "Voile courbe", BuiltInCategory.OST_Walls, () => [new Solid { Faces = [new CylindricalFace { Area = 500 }] }]),
    Creer(104, "Voile abîmé", BuiltInCategory.OST_Walls, () => throw new InvalidOperationException("géométrie")),
    Creer(105, "Mur-rideau", BuiltInCategory.OST_Walls, () => []),
    Creer(201, "Dalle 25", BuiltInCategory.OST_Floors, () => [new GeometryInstance { Contenu = [Plaque(Rectangle(0, 0, 10, 6), [Rectangle(2, 2, 0.4, 1.2)], [], 0.25, (u, v, w) => new(u, v, w + 4))] }], -1),
] };
doc.ActiveProjectLocation.Calcul = p => new ProjectPosition
    { EastWest = 100 / Pied + p.X * c30 - p.Y * s30, NorthSouth = 200 / Pied + p.X * s30 + p.Y * c30, Elevation = 50 / Pied + p.Z };

// --- objets de réservation dans le voile 101 : un pas percé, un percé, un refusé, un en l'air, et une étiquette sans volume
FamilyInstance Poser(long id, string famille, P centre, double l, double p, double h, bool rond, params Parameter[] cases)
{
    XYZ Pt(double x, double y, double z) => new((centre.X + x) / Pied, (centre.Y + y) / Pied, (centre.Z + z) / Pied);
    var aretes = new List<Edge>();
    foreach (var y in new[] { -p / 2, p / 2 })
        aretes.Add(new Edge((rond ? Cercle(0, 0, l / 2) : Rectangle(-l / 2, -h / 2, l, h)).Select(q => Pt(q.U, y, q.V)).ToArray()));
    return new FamilyInstance { Id = new(id), Name = "Type", Type = BuiltInCategory.OST_GenericModel, LevelId = new(1), Symbol = new() { FamilyName = famille },
        Parameters = [.. cases], Forme = () => l == 0 ? [] : [new GeometryInstance { Contenu = [new Solid { Edges = aretes, Faces = [rond ? new CylindricalFace() : new PlanarFace()] }] }] };
}
doc.Elements.AddRange([
    Poser(901, "RSV_ROND", new(7.5, 0.1, 2.5), 0.14, 0.2, 0.14, true, new("Reservation_Validée", 0), new("Structure", 1), new("RSV_Statut_Avis", "")),
    Poser(902, "Réservation rectangulaire", new(1.4, 0.1, 2.85), 0.8, 0.2, 0.5, false, new("Reservation_Validée", 1), new("RSV_Statut", "BPE")),
    Poser(903, "RSV_RECT", new(3.9, 0.1, 0.8), 0.3, 0.2, 0.2, false, new("Reservation_Refusée", 1), new("Profondeur_Reservation", 1, "length")),
    Poser(904, "RSV_RECT", new(20, 20, 1), 0.3, 0.2, 0.2, false),
    Poser(905, "RSV_Etiquette", new(3, 0.1, 1.3), 0, 0, 0, false),
    Poser(906, "Fourreau", new(3, 0.1, 1.3), 0.1, 0.2, 0.1, true)]);

var options = new Options();
List<Paroi> Lire(ICollection<ElementId>? ids = null) => Lecture.Chercher(doc, ids).Select(e => Lecture.Lire(doc, e, options)).OfType<Paroi>().ToList();
string Resume(Paroi p) => string.Join(" | ", p.Trous.Select(t => $"{t.Forme} {t.Dimensions} {(t.Traversant ? "traverse" : "un côté")}"));

var parois = Lire();
Verifier("parois lues, sans le mur-rideau", string.Join(",", parois.Select(p => p.Id)), "101,102,103,104,201");
Verifier("voile percé", Resume(parois[0]), "rectangulaire 800 x 500 traverse | rond Ø200 traverse | rectangulaire 300 x 300 un côté");
Verifier("voile plein", (parois[1].Trous.Count, parois[1].Bords.Count), (0, 1));
Verifier("paroi courbe", parois[2].NonLu, "paroi courbe");
Verifier("paroi illisible", parois[3].NonLu, "forme illisible (géométrie)");
Verifier("trémie de dalle", Resume(parois[4]), "rectangulaire 1200 x 400 traverse");

// Mur en biais et dalle en pente
double ca = Math.Cos(0.6), sa = Math.Sin(0.6), cp = Math.Cos(0.05), sp = Math.Sin(0.05);
doc.Elements.Add(Creer(301, "Biais", BuiltInCategory.OST_Roofs, () => [Plaque(Rectangle(0, 0, 6, 3), [Rectangle(2, 1, 0.6, 0.3)], [], 0.2, (u, v, w) => new(u * ca - w * sa, u * sa + w * ca, v))]));
doc.Elements.Add(Creer(302, "Pente", BuiltInCategory.OST_Roofs, () => [Plaque(Rectangle(0, 0, 6, 5), [Cercle(2, 1, 0.15)], [], 0.2, (u, v, w) => new(u * cp - w * sp, v, u * sp + w * cp))]));
var speciales = Lire([new(301), new(302)]);
Verifier("mur en biais", Resume(speciales[0]), "rectangulaire 600 x 300 traverse");
Verifier("dalle en pente", Resume(speciales[1]), "rond Ø300 traverse");

var posees = Reservations.Lire(doc, options);
Reservations.Situer(posees, parois);
Verifier("réservations", string.Join(" | ", posees.Select(r => $"{r.Id} {r.Forme} {r.Dimensions} {r.Situation} {r.Paroi} [{string.Join(", ", r.Cases)}]")),
    "901 rond Ø140 réservation pas percée 101 [] | 902 rectangulaire 800 x 500 réservation percée 101 [RSV_Statut : BPE, Reservation_Validée] | " +
    "903 rectangulaire 300 x 200 réservation pas percée 101 [Reservation_Refusée] | 904 rectangulaire 300 x 200 réservation hors paroi  []");

// Une réservation de dalle collée à un voile plein : elle est percée. Et deux voiles accolés dont un seul est percé : elle ne l'est pas.
List<P> Plan(Func<double, double, P> f, double u, double v, double l, double h) => Rectangle(u, v, l, h).Select(q => f(q.U, q.V)).ToList();
Paroi Pleine(long id, Func<double, double, P> f, params Trou[] trous) => new() { Id = id, Bords = [Plan(f, 0, 0, 6, 6)], Trous = [.. trous] };
Trou Perce(Func<double, double, P> f) => new() { Contour = Plan(f, 2.8, 2.8, 0.4, 0.4) };
P AuSol(double u, double v) => new(u, v, 3);
P Voile1(double u, double v) => new(3.15, u, v);
P Voile2(double u, double v) => new(3.0, u, v);
string Situer(bool rond, P passage, params Paroi[] murs)
{
    var r = new Reservation { Rond = rond, Centre = new(3, 3, 3), Axes = passage.Z > 0 ? [new(0.2, 0, 0), new(0, 0.2, 0), new(0, 0, 0.12)] : [new(passage.X < 1 ? 0.2 : 0.12, 0, 0), new(0, 0.2, 0), new(0, 0, 0.2)] };
    Reservations.Situer([r], [.. murs]);
    return $"{r.Percee} {r.Paroi}";
}
P versLeBas = new(0, 0, 1), aTravers = new(1, 0, 0);
Verifier("dalle percée contre un voile, rectangulaire", Situer(false, versLeBas, Pleine(1, Voile1), Pleine(2, AuSol, Perce(AuSol))), "True 2");
Verifier("dalle percée contre un voile, rond", Situer(true, versLeBas, Pleine(1, Voile1), Pleine(2, AuSol, Perce(AuSol))), "True 2");
Verifier("dalle pas percée contre un voile, rond", Situer(true, versLeBas, Pleine(1, Voile2), Pleine(2, AuSol)), "False 2");
Verifier("rond aussi profond que large, seul dans son voile", Situer(true, new P(0.99, 0, 0), Pleine(1, Voile1)), "False 1");
Verifier("deux voiles, un seul percé", Situer(false, aTravers, Pleine(1, Voile1), Pleine(2, Voile2, Perce(Voile2))), "False 1");

Verifier("affichage d'une sélection", Fichier.Resume(Lire([new(101)]), posees).Replace("\r", ""),
    "Voile \"20\" (ID 101)\n  rectangulaire 800 x 500 mm, bas à 2,60 m du niveau RDC\n  rond Ø200 mm, bas à 2,90 m du niveau RDC\n" +
    "  rectangulaire 300 x 300 mm, bas à 1,00 m du niveau RDC, vu d'un seul côté\n" +
    "  Réservation posée, PAS PERCÉE : rond Ø140 mm, bas à 2,43 m du niveau RDC (ID 901, aucune case cochée)\n" +
    "  Réservation posée, PAS PERCÉE : rectangulaire 300 x 200 mm, bas à 0,70 m du niveau RDC (ID 903, Reservation_Refusée)\n");

var sortie = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "trous-PRJ_STR_R12.json");
var csv = Fichier.Ecrire(sortie, "PRJ_STR_R12", "2024", Lecture.Reperes(doc), parois, posees);
var lignes = File.ReadAllLines(csv);
Verifier("tableau Excel", lignes[1], "trou;101;Murs;Voile \"20\";RDC;rectangulaire;800;500;traverse;2,60;101,229;200,671;52,850");
Verifier("lignes du tableau", lignes.Length, 9);
Verifier("réservation dans le tableau", lignes[5], "réservation pas percée;901;RSV_ROND;Type;RDC;rond;140;140;paroi 101, aucune case cochée;2,43;106,534;203,683;52,500");
using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(sortie)); // plante si la virgule décimale s'y glisse
Verifier("nom relu avec ses guillemets", json.RootElement.GetProperty("parois").GetProperty("101").GetProperty("type").GetString(), "Voile \"20\"");
Verifier("coordonnées partagées", json.RootElement.GetProperty("reperes").GetProperty("partage")[0][1].GetDouble(), 200.0);

// L'onglet du bouton
string Onglet(byte[]? contenu)
{
    var f = Path.GetTempFileName();
    if (contenu == null) File.Delete(f); else File.WriteAllBytes(f, contenu);
    var nom = Ruban.LireOnglet(f);
    File.Delete(f);
    return nom;
}
string Panneaux(UIApplication ui) => string.Join(" | ", ui.Onglets.Select(o => $"{o.Key} : {string.Join(", ", o.Value.Select(p => p.Name))}"));
Verifier("onglet.txt livré", Onglet(File.ReadAllBytes("../onglet.txt")), "Synthèse");
Verifier("onglet.txt modifié", Onglet(Encoding.UTF8.GetBytes("\uFEFF# aide\r\n\r\n  Mes Outils BIM \r\n")), "Mes Outils BIM");
Verifier("onglet.txt en ANSI", Onglet(Encoding.Latin1.GetBytes("Équipe")), "Équipe");
Verifier("onglet.txt absent ou vide", Onglet(null) + Onglet([]), "SynthèseSynthèse");
var ui = new UIApplication();
ui.CreateRibbonTab("Mes Outils"); ui.CreateRibbonPanel("Mes Outils", "Export");
Ruban.Panneau(ui, "Mes Outils", "Réservations"); Ruban.Panneau(ui, "Mes Outils", "Réservations");
Verifier("ajout dans un onglet existant", Panneaux(ui), "Mes Outils : Export, Réservations");
Ruban.Panneau(ui, "Nouveau", "Réservations"); Ruban.Panneau(ui, "Architecture", "Réservations");
Verifier("onglet à créer, puis onglet de Revit", Panneaux(ui), "Mes Outils : Export, Réservations | Nouveau : Réservations | Compléments : Réservations");

// Une grosse maquette
var debut = DateTime.Now;
var grosse = new Document { Elements = Enumerable.Range(1000, 5000).Select(i => { var e = Creer(i, "V", BuiltInCategory.OST_Walls, doc.Elements[1].Forme); return e; }).ToList() };
var n = Lecture.Chercher(grosse).Count(e => Lecture.Lire(grosse, e, options)!.Trous.Count == 3);
Verifier("5 000 parois", n, 5000);
Console.WriteLine($"       calcul seul, sans la lecture par Revit : {(DateTime.Now - debut).TotalSeconds:0.0} s");

// --- Détecter les clashs : une maquette de synthèse avec la structure, tournée de 30°, et le CVC en lien
XYZ Pt3(double x, double y, double z) => new(x / Pied, y / Pied, z / Pied);
Solid Pave(double x, double y, double z, double l, double p, double h, List<(double U, double V)>? rond = null, char axe = 'y')
{
    // Un contour extrudé : un pavé, ou un tube dont « rond » donne la section, le long de y ou de z.
    var c = rond ?? Rectangle(x, y, l, p);
    XYZ S((double U, double V) q, bool fin) => rond == null ? Pt3(q.U, q.V, fin ? z + h : z) : axe == 'z' ? Pt3(q.U, q.V, fin ? z + h : z) : Pt3(q.U, fin ? y + p : y, q.V);
    int n = c.Count;
    var t = new List<int>();
    for (var i = 0; i < n; i++) { var j = (i + 1) % n; t.AddRange([i, j, n + j, i, n + j, n + i]); if (i > 0 && i < n - 1) t.AddRange([0, i + 1, i, n, n + i, n + i + 1]); }
    return new Solid { Decoupe = new Mesh([.. c.Select(q => S(q, false)), .. c.Select(q => S(q, true))], [.. t]) };
}
Solid AvecFaces(Solid s, Solid faces) { s.Faces = faces.Faces; return s; }
void Placer(Element e, long id, BuiltInCategory type, string categorie, long typeId, Solid s)
    { e.Id = new(id); e.Type = type; e.Category = new() { Name = categorie, Id = new((long)type) }; e.TypeId = new(typeId); e.Forme = () => [s]; }
Element Objet(long id, BuiltInCategory type, string categorie, long typeId, Solid s) { var e = new Element { LevelId = new(1) }; Placer(e, id, type, categorie, typeId, s); return e; }

var structure = new Document { Title = "PRJ_STR_R12", Elements = [
    new Level { Id = new(1), Name = "Niv 0", ProjectElevation = 0 },
    new ElementType { Id = new(11), FamilyName = "Mur de base", Name = "Voile BA 20" }, new ElementType { Id = new(12), FamilyName = "Sol", Name = "Dalle 25" },
    new ElementType { Id = new(13), FamilyName = "Béton - Poutre rectangulaire", Name = "30x60" },
    Objet(501, BuiltInCategory.OST_Walls, "Murs", 11, AvecFaces(Pave(0, 5, 0, 8, 0.2, 3), Plaque(Rectangle(0, 0, 8, 3), [], [], 0.2, (u, v, w) => new(u, 5 + w, v)))),
    Objet(502, BuiltInCategory.OST_Floors, "Sols", 12, AvecFaces(Pave(0, 0, 3, 8, 10, 0.25), Plaque(Rectangle(0, 0, 8, 10), [], [], 0.25, (u, v, w) => new(u, v, 3 + w)))),
    Objet(503, BuiltInCategory.OST_StructuralFraming, "Ossature", 13, Pave(0, 8, 2.4, 8, 0.3, 0.6)),
    new FamilyInstance { Symbol = new() { FamilyName = "RSV_RECT" } },
] };
var reservee = (FamilyInstance)structure.Elements[^1]; // posée sur le passage du tube 703, pas percée
Placer(reservee, 590, BuiltInCategory.OST_GenericModel, "Modèles génériques", -1, Pave(5.8, 4.9, 1.3, 0.4, 0.4, 0.4));
reservee.Forme = () => { var s = Pave(5.8, 4.9, 1.3, 0.4, 0.4, 0.4); s.Edges = [new Edge([.. s.Decoupe!.Vertices])]; return [s]; };

var cvc = new Document { Title = "PRJ_CVC_R25", Elements = [
    new Level { Id = new(1), Name = "RDC", ProjectElevation = 0 }, new ElementType { Id = new(21), FamilyName = "Gaine rectangulaire", Name = "Acier galva" },
    new ElementType { Id = new(25), FamilyName = "Réservoir", Name = "500 L" },
    new ElementType { Id = new(22), FamilyName = "Canalisation", Name = "Acier T10" }, new MEPSystemType { Id = new(23), Name = "Air neuf", MaterialId = new(24) }, new Element { Id = new(24), Name = "AN" },
    Objet(701, BuiltInCategory.OST_DuctCurves, "Gaine", 21, Pave(2, 1, 1.2, 0.5, 6, 0.3)),                                          // traverse le voile 501
    Objet(702, BuiltInCategory.OST_PipeCurves, "Canalisation", 22, Pave(0, 7, 0, 0, 2, 0, Cercle(4, 2.7, 0.05))),                    // traverse la poutre 503
    Objet(703, BuiltInCategory.OST_PipeCurves, "Canalisation", 22, Pave(0, 1, 0, 0, 5, 0, Cercle(6, 1.5, 0.05))),                    // dans sa réservation
    Objet(704, BuiltInCategory.OST_PipeCurves, "Canalisation", 22, Pave(0, 0, 2.9, 0, 0, 0.6, Cercle(1, 1, 0.04), 'z')),             // traverse la dalle 502
    Objet(705, BuiltInCategory.OST_DuctCurves, "Gaine", 21, Pave(7, 5.17, 0.5, 0.4, 2, 0.4)),                                       // entre de 30 mm dans le voile
    Objet(706, BuiltInCategory.OST_PipeCurves, "Canalisation", 22, Pave(0, 1, 0, 0, 6, 0, Cercle(3, 30, 0.05))),                     // hors de la zone
    Objet(707, BuiltInCategory.OST_DuctCurves, "Gaine", 21, Pave(1, 1, 1.2, 0.5, 6, 0.3)),                                          // démolie
    Objet(708, BuiltInCategory.OST_DuctFitting, "Raccords de gaine", 21, new Solid { Illisible = true, Faces = [new Autodesk.Revit.DB.Face { Maille = Pave(2, 7, 1.2, 0.5, 2, 0.3).Decoupe }] }), // découpé face par face, sans conflit
    Objet(709, BuiltInCategory.OST_MechanicalEquipment, "Équipement de génie climatique", 25, Pave(3.5, 4, 0.2, 0.5, 1.1, 0.8)),
    // Luminaires sous la dalle : la lumière descend sur 2 m et englobe la gaine 701. Le style est sur le volume, ou seulement sur ses faces.
    new GraphicsStyle { Id = new(26), GraphicsStyleCategory = new() { Name = "Source lumineuse", Id = new((long)BuiltInCategory.OST_LightingFixtureSource), Parent = new() { Name = "Luminaires" } } },
    Objet(710, BuiltInCategory.OST_LightingFixtures, "Luminaires", 25, Pave(5, 4, 2.8, 0.3, 0.3, 0.1)),
    Objet(711, BuiltInCategory.OST_LightingFixtures, "Luminaires", 25, Pave(2, 4, 2.8, 0.3, 0.3, 0.1)),
] };
foreach (var id in new[] { 710, 711 })
{
    var lumiere = Pave(1, 1, 0.8, 5, 5, 2);
    if (id == 710) lumiere.GraphicsStyleId = new(26); else lumiere.Faces = [new Autodesk.Revit.DB.Face { GraphicsStyleId = new(26) }];
    var (luminaire, appareil) = (cvc.Elements.Find(e => e.Id.Value == id)!, Pave(id == 710 ? 5 : 2, 4, 2.8, 0.3, 0.3, 0.1));
    luminaire.Forme = () => [appareil, new GeometryInstance { Contenu = [lumiere] }];
}
cvc.Elements.Find(e => e.Id.Value == 707)!.DemolishedPhaseId = new(5);
cvc.Elements.Find(e => e.Id.Value == 701)!.Reglages[BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM] = new("Type de système", new ElementId(23));
double c3 = Math.Cos(Math.PI / 6), s3 = Math.Sin(Math.PI / 6);
Transform Pose() => new() { BasisX = new(c3, s3, 0), BasisY = new(-s3, c3, 0), Origin = Pt3(10, 20, 0) }; // les deux lots sont tournés pareil
P Synthese(double x, double y, double z) => new(10 + x * c3 - y * s3, 20 + x * s3 + y * c3, z);
XYZ Bout(double x, double y) { var p = Synthese(x, y, 0); return Pt3(p.X, p.Y, 0); }
var synthese = new Document { Title = "PRJ_SYN", Elements = [
    new Level { Id = new(2), Name = "R+1", ProjectElevation = 3.25 / Pied }, new Level { Id = new(1), Name = "RDC", ProjectElevation = 0 },
    new RevitLinkInstance { Id = new(31), Name = "PRJ_STR_R12.rvt : 4 : emplacement <Non partagé>", Lien = structure, Position = Pose() },
    new RevitLinkInstance { Id = new(32), Name = "PRJ_CVC_R25.rvt : 5 : emplacement <Non partagé>", Lien = cvc, Position = Pose() },
    new RevitLinkInstance { Id = new(33), Name = "PRJ_ELE_R03.rvt : 6 : emplacement <Non partagé>" },
    new Grid { Id = new(41), Name = "A", Curve = new Line(Bout(0, 0), Bout(0, 10)) }, new Grid { Id = new(42), Name = "B", Curve = new Line(Bout(6, 0), Bout(6, 10)) },
    new Grid { Id = new(43), Name = "1", Curve = new Line(Bout(0, 5), Bout(8, 5)) }, new Grid { Id = new(44), Name = "2", Curve = new Line(Bout(0, 9), Bout(8, 9)) },
] };
synthese.ActiveProjectLocation.Calcul = p => new ProjectPosition { EastWest = p.X + 1000 / Pied, NorthSouth = p.Y - 500 / Pied, Elevation = p.Z + 50 / Pied };

var (maquettes, dechargees) = Detection.Maquettes(synthese);
Verifier("liens chargés et déchargés", string.Join(", ", maquettes.Select(m => m.Nom.Split(' ')[0])) + " / " + dechargees.Count, "PRJ_SYN, PRJ_CVC_R25.rvt, PRJ_STR_R12.rvt / 1");
Verifier("niveaux, du bas vers le haut", string.Join(", ", Detection.Niveaux(maquettes).Select(n => $"{n.Nom} {n.Altitude:0.00}")), "RDC 0,00, R+1 3,25");
var partage = Lecture.Reperes(synthese)["partage"];
var etapes = new HashSet<string>();
Resultat Detecter(Zone zone, Action<string, int, int>? suivre = null) => Detection.Lancer(maquettes, [(maquettes[1], "CVC"), (maquettes[2], "STR")], [(maquettes[2], "STR"), (maquettes[1], "CVC")], zone, 0.001, partage, suivre ?? ((t, _, _) => { lock (etapes) etapes.Add(t); }));
var trouve = Detecter(new Zone(-0.5, 3.25));
Verifier("A contre B et B contre A : un seul test", string.Join(", ", trouve.Tests.Select(t => t.Nom)), "CVC vs STR");
string Fiche(Conflit c) => $"{c.A.Element.Id.Value}/{c.B.Element.Id.Value} {c.Repere} {c.Niveau} {c.Passage!.Etat} {c.Passage.Forme} {c.Passage.LargeurMm}x{c.Passage.HauteurMm} {Detection.Enfoncement(c) * 1000:0}";
Verifier("conflits trouvés", "\n" + string.Join("\n", trouve.Tests[0].Conflits.Select(Fiche)), "\n" + string.Join("\n",
    "701/501 1-A RDC oui rectangulaire 500x300 500", "709/501 1-B RDC non rectangulaire 500x800 100", "702/503 2-B RDC oui rond 100x100 100", "703/501 1-B RDC oui rond 100x100 100",
    "704/502 1-A RDC oui rond 80x80 80", "705/501 1-B RDC non rectangulaire 400x400 30"));
var axeAttendu = Synthese(2.25, 5.1, 1.35);
Verifier("axe du passage", (trouve.Tests[0].Conflits[0].Passage!.Axe - axeAttendu).Norme < 0.001, true);
Verifier("démolis et illisibles", $"{trouve.Demolis} {trouve.SansForme.Count}", "1 0");
Verifier("volumes de lumière ignorés", trouve.Lumieres, 2);
Verifier("étapes affichées", etapes.Count >= 4, true);
P[] demi = [new P(c3, s3, 0) * 1, new P(-s3, c3, 0) * 1, new P(0, 0, 5)];
Verifier("zone de coupe autour de la gaine", string.Join(" ", Detecter(new Zone(-0.5, 3.25, Synthese(2, 5, 0), demi)).Tests[0].Conflits.Select(c => c.A.Element.Id.Value)), "701");
var arrete = false;
try { Detecter(new Zone(-0.5, 3.25), (t, _, _) => { if (t.StartsWith("Lecture des formes")) throw new OperationCanceledException(); }); } catch (OperationCanceledException) { arrete = true; }
Verifier("annulation", arrete, true);
trouve = Detecter(new Zone(-0.5, 3.25));
var rapport = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "clashs-RDC.xml");
Rapport.Ecrire(rapport, synthese.Title, trouve, new Zone(-0.5, 3.25), 0.001, partage);
Verifier("rapport lisible", System.Xml.Linq.XDocument.Load(rapport).Descendants("clashresult").Count(), 6);

Verifier("même maquette, autre indice", $"{Memoire.MemeMaquette("PRJ_B_7010_XX_02_0023.rvt : 5 : a", "PRJ_B_7010_XX_02_0024.rvt : 9 : a")} {Memoire.MemeMaquette("PRJ_B_7010_XX_02_0023", "PRJ_B_7020_XX_02_0023")} {Memoire.MemeMaquette("PRJ_CVC_R25", "PRJ_CVC_R26")} {Memoire.MemeMaquette("PRJ_CVC_R25", "PRJ_STR_R25")}", "True False True False");
Verifier("lot deviné", $"{Memoire.DevinerLot("PRJ_CVC_R25.rvt : 5 : a")} {Memoire.DevinerLot("PRJ_GO_02")} [{Memoire.DevinerLot("PRJ_7010_02")}]", "CVC STR []");

// --- La maquette de synthèse où les réseaux sont copiés : tous les lots dans le même fichier, la structure en lien
var copie = new Document { Title = "PRJ_SYN", Elements = [
    new Level { Id = new(1), Name = "RDC", ProjectElevation = 0 }, new Level { Id = new(2), Name = "R+1", ProjectElevation = 3.25 / Pied },
    new ElementType { Id = new(21), FamilyName = "Gaine rectangulaire", Name = "Acier galva" }, new ElementType { Id = new(22), FamilyName = "Canalisation", Name = "PVC" },
    new ElementType { Id = new(27), FamilyName = "Chemin de câbles", Name = "Dalle marine" }, new ElementType { Id = new(28), FamilyName = "Isolation", Name = "19 mm" },
    new MEPSystemType { Id = new(51), Name = "Chauffage aller", SystemClassification = MEPSystemClassification.SupplyHydronic },
    new MEPSystemType { Id = new(52), Name = "EU", SystemClassification = MEPSystemClassification.Sanitary },
    new RevitLinkInstance { Id = new(31), Name = "PRJ_STR_R12.rvt : 4 : emplacement <Non partagé>", Lien = structure },
] };
copie.ActiveProjectLocation.Calcul = p => new ProjectPosition { EastWest = 1000 / Pied + p.X * c30 - p.Y * s30, NorthSouth = 500 / Pied + p.X * s30 + p.Y * c30, Elevation = p.Z + 50 / Pied }; // coordonnées partagées décalées et tournées
T Copier<T>(T e, long id, BuiltInCategory type, string categorie, long typeId, Solid s, long systeme = 0) where T : Element
{
    e.LevelId = new(1);
    Placer(e, id, type, categorie, typeId, s);
    if (systeme > 0) e.Reglages[BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM] = new("Type de système", new ElementId(systeme));
    copie.Elements.Add(e);
    return e;
}
Copier(new MEPCurve(), 801, BuiltInCategory.OST_DuctCurves, "Gaine", 21, Pave(2, 1, 1.2, 0.5, 6, 0.3));                                   // traverse le voile en lien
Copier(new MEPCurve(), 802, BuiltInCategory.OST_PipeCurves, "Canalisation", 22, Pave(0, 1.5, 0, 0, 1, 0, Cercle(2.2, 1.35, 0.05)), 51);    // chauffage dans la gaine : même lot
Copier(new MEPCurve(), 803, BuiltInCategory.OST_PipeCurves, "Canalisation", 22, Pave(0, 3, 0, 0, 1, 0, Cercle(2.3, 1.4, 0.05)), 52);       // EU dans la gaine
Copier(new InsulationLiningBase { HostElementId = new(803) }, 805, BuiltInCategory.OST_PipeInsulations, "Isolations", 28, Pave(0, 3, 0, 0, 1, 0, Cercle(2.3, 1.4, 0.07)));
Copier(new Element(), 804, BuiltInCategory.OST_CableTray, "Chemins de câbles", 27, Pave(2.1, 5.5, 1.3, 0.3, 0.5, 0.1));                    // dans la gaine et dans rien d'autre
var ballon = Copier(new FamilyInstance { MEPModel = new() { ConnectorManager = new() } }, 806, BuiltInCategory.OST_MechanicalEquipment, "Équipement de génie climatique", 21, Pave(5, 1, 0.2, 0.5, 0.5, 0.8));
var evacuation = Copier(new MEPCurve { ConnectorManager = new() }, 807, BuiltInCategory.OST_PipeCurves, "Canalisation", 22, Pave(0, 1.4, 0, 0, 2, 0, Cercle(5.2, 0.5, 0.05)), 52); // raccordée au 806
Copier(new InsulationLiningBase { HostElementId = new(807) }, 808, BuiltInCategory.OST_PipeInsulations, "Isolations", 28, Pave(0, 1.4, 0, 0, 2, 0, Cercle(5.2, 0.5, 0.07)));
Copier(new FamilyInstance { SuperComponent = ballon }, 809, BuiltInCategory.OST_ElectricalEquipment, "Équipement électrique", 27, Pave(5.1, 1.1, 0.4, 0.2, 0.2, 0.2));  // coffret compris dans la famille du 806
Copier(new DirectShape { ApplicationId = Detection.Signature }, 899, BuiltInCategory.OST_GenericModel, "Modèles génériques", -1, Pave(2, 3, 1.2, 0.5, 0.5, 0.5));          // notre propre repère
ballon.MEPModel!.ConnectorManager!.Connectors.Add(new() { Owner = ballon, AllRefs = [new() { Owner = evacuation }] });

var (ensemble, _) = Detection.Maquettes(copie);
var modes = Decoupage.Modes(ensemble[0]);
string Lignes(List<Maquette> parties) => string.Join(" | ", parties.Select(m => $"{m.Libelle} [{m.Lot}]"));
Verifier("séparations proposées", string.Join(", ", modes.Select(m => m.Nom)), "par nature d'objet, ne pas séparer");
Verifier("séparation par nature", Lignes(modes[0].Parties), "Maquette ouverte : gaines et équipements de CVC [CVC] | Maquette ouverte : tuyaux de chauffage et de climatisation [CVC] | " +
    "Maquette ouverte : autres tuyaux et sanitaires [PLB] | Maquette ouverte : électricité [ELE]");
Verifier("maquette d'un seul lot : une ligne", string.Join(", ", Decoupage.Modes(maquettes[1]).Select(m => m.Nom)), "ne pas séparer, par nature d'objet");
Verifier("sans réseau : rien à séparer", Decoupage.Modes(maquettes[2]).Count, 1);

var lots = modes[0].Parties.Select(m => (m, m.Lot)).ToList();
var enFace = lots.Append((ensemble[1], "STR")).ToList();
var dansCopie = Detection.Lancer(ensemble, lots, enFace, new Zone(-0.5, 3.25), 0.001, Lecture.Reperes(copie)["partage"], (_, _, _) => { });
Verifier("un lot n'est pas comparé avec lui-même", string.Join(", ", dansCopie.Tests.Select(t => t.Nom)),
    "CVC vs PLB, CVC vs ELE, CVC vs STR, CVC vs PLB, CVC vs ELE, CVC vs STR, PLB vs ELE, PLB vs STR, ELE vs STR");
Verifier("conflits entre lots copiés, sans les objets raccordés", string.Join(" ", dansCopie.Tests.SelectMany(t => t.Conflits.Select(c => $"{t.Nom}:{c.A.Element.Id.Value}/{c.B.Element.Id.Value}"))),
    "CVC vs PLB:801/805 CVC vs PLB:801/803 CVC vs ELE:801/804 CVC vs STR:801/501");
Verifier("trous de la structure en lien seulement", dansCopie.Trous.Count, 1);
var rapportCopie = args.Length > 2 ? args[2] : Path.Combine(Path.GetTempPath(), "clashs-copie.xml");
Rapport.Ecrire(rapportCopie, copie.Title, dansCopie, new Zone(-0.5, 3.25), 0.001, Lecture.Reperes(copie)["partage"]);

copie.Worksets.AddRange([new(1, "CVC"), new(2, "PRJ-PLB"), new(3, "Vide")]);
foreach (var e in copie.Elements) e.WorksetId = new(e.Id.Value is 803 or 805 or 807 or 808 ? 2 : 1);
Verifier("séparation par sous-projet", Lignes(Decoupage.Modes(ensemble[0])[1].Parties), "Maquette ouverte : sous-projet CVC [CVC] | Maquette ouverte : sous-projet PRJ-PLB [PLB]");
foreach (var e in copie.Elements) e.WorksetId = new(1);
Verifier("tout dans un seul sous-projet : pas proposé", string.Join(", ", Decoupage.Modes(ensemble[0]).Select(m => m.Nom)), "par nature d'objet, ne pas séparer");
Verifier("lot en double", string.Join(", ", Decoupage.EnDouble([.. lots, (maquettes[1], "cvc"), (ensemble[1], "STR")])), "CVC");
string Partie(string titre, string nature) => titre + Decoupage.Separateur + nature;
Verifier("souvenir d'une partie", $"{Memoire.MemeMaquette(Partie("PRJ_SYN_01", "gaines"), Partie("PRJ_SYN_02", "gaines"))} {Memoire.MemeMaquette(Partie("PRJ_SYN_01", "gaines"), Partie("PRJ_SYN_01", "électricité"))} {Memoire.MemeMaquette(Partie("PRJ_SYN_01", "gaines"), "PRJ_SYN_01")}", "True False False");
Verifier("séparation retenue", $"{Decoupage.Choisir(modes, [])} {Decoupage.Choisir(modes, [["1", "0", "SYN", "PRJ_SYN"], ["1", "0", "CVC", modes[0].Parties[0].Nom]])} {Decoupage.Choisir(modes, [["1", "0", "CVC", modes[0].Parties[0].Nom], ["1", "0", "SYN", "PRJ_SYN"]])}", "0 1 0");


// --- Le suivi Excel, tel qu'Excel l'enregistre : textes partagés, texte à plusieurs polices, cases vides absentes
string Classeur(bool chemins, params (string Onglet, string[][] Lignes)[] onglets)
{
    var chemin = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".xlsx");
    using var zip = System.IO.Compression.ZipFile.Open(chemin, System.IO.Compression.ZipArchiveMode.Create);
    void Ecrire(string nom, string contenu) { using var w = new StreamWriter(zip.CreateEntry(nom).Open()); w.Write(contenu); }
    const string N = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";
    var textes = new List<string>();
    string Case(string v, int i, int j)
    {
        if (v == "") return "";
        var ou = $"{(char)('A' + j)}{i + 1}";
        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return $"<c r=\"{ou}\"><v>{v}</v></c>";
        if (v.StartsWith("!")) return $"<c r=\"{ou}\" t=\"inlineStr\"><is><t>{v.Substring(1)}</t></is></c>";
        textes.Add(v);
        return $"<c r=\"{ou}\" s=\"3\" t=\"s\"><v>{textes.Count - 1}</v></c>";
    }
    for (var k = 0; k < onglets.Length; k++)
        Ecrire($"xl/worksheets/sheet{k + 1}.xml", $"<worksheet {N}><sheetData>{string.Concat(onglets[k].Lignes.Select((l, i) => $"<row r=\"{i + 1}\">{string.Concat(l.Select((v, j) => Case(v, i, j)))}</row>"))}</sheetData></worksheet>");
    Ecrire("xl/workbook.xml", $"<workbook {N}><sheets>{string.Concat(onglets.Select((o, k) => $"<sheet name=\"{o.Onglet}\" sheetId=\"{k + 1}\" r:id=\"rId{k + 5}\"/>"))}</sheets></workbook>");
    Ecrire("xl/_rels/workbook.xml.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">{string.Concat(onglets.Select((_, k) => $"<Relationship Id=\"rId{k + 5}\" Target=\"{(chemins ? "/xl/" : "")}worksheets/sheet{k + 1}.xml\"/>"))}</Relationships>");
    Ecrire("xl/sharedStrings.xml", $"<sst {N}>{string.Concat(textes.Select(t => t.Contains('|') ? $"<si><r><t>{t.Split('|')[0]}</t></r><r><t xml:space=\"preserve\">{t.Split('|')[1]}</t></r></si>" : $"<si><t>{t}</t></si>"))}</sst>");
    return chemin;
}
string[] entete = ["N°", "Tri proposé", "Tri validé", "Sujet", "Lots", "Trou dans Revit", "Responsable", "Commentaire"];
string[] enteteDetail = ["N°", "Distance (mm)", "Niveau", "Repère", "X (m)", "Y (m)", "Z (m)", "ID 1", "Fichier 1", "ID 2", "Fichier 2"];
foreach (var chemins in new[] { true, false })
{
    var classeur = Classeur(chemins, ("Résumé", [["Suivi des clashs"]]),
        ("Sujets", [entete, ["S-001", "À arbitrer", "", "Gaine / Poutre", "CVC / STR", "", "", "Baisser |la gaine"], ["S-002", "À arbitrer", "Réservation", "Tube / Voile", "PLB / STR", "", "Paul", ""],
                    ["S-003", "Réservation", "À ignorer", "x", "ELE / STR"], ["S-004", "À arbitrer", "", "Sans position", "CVC / PLB"]]),
        ("Sujets ARC", [entete, ["S-005", "!À arbitrer", "", "Gaine / Cloison", "CVC / ARC"]]),
        ("Sortis", [entete, ["S-900", "À arbitrer", "", "Ancien", "CVC / STR"]]),
        ("Détail", [enteteDetail, ["S-001", "-20", "RDC", "A-1", "10", "20", "3.5", "!701", "PRJ_CVC.rvt", "501", "PRJ_STR.rvt"], ["S-001", "-80.5", "RDC", "A-2", "10.2", "20", "3.5", "702", "PRJ_CVC.rvt", "501", "PRJ_STR.rvt"],
                    ["S-001", "-10", "R+1", "B-2", "15", "20", "3.5", "703", "PRJ_CVC.rvt", "501", "PRJ_STR.rvt"], ["S-002", "", "", "", "1", "2", "3", "", "PRJ_PLB.rvt", "502", ""], ["S-005", "-5", "", "", "1", "2", "3", "7", "", "8", ""], ["S-004", "-5", "", "", "", "", "", "7", "", "8", ""]]));
    // Excel garde le fichier ouvert pendant qu'on le lit
    using var excel = new FileStream(classeur, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
    var lus = Suivi.Lire(classeur);
    Verifier("sujets lus", string.Join(" | ", lus.Select(s => $"{s.Numero} {s.Tri} {s.Titre} {s.Lots} {s.Responsable} {s.Commentaire} [{s.APart}] {s.Endroits.Count}")),
        "S-001 À arbitrer Gaine / Poutre CVC / STR  Baisser la gaine [] 2 | S-002 Réservation Tube / Voile PLB / STR Paul  [] 1 | S-003 À ignorer x ELE / STR   [] 0 | S-004 À arbitrer Sans position CVC / PLB   [] 0 | S-005 À arbitrer Gaine / Cloison CVC / ARC   [ARC] 1");
    Verifier("un repère par endroit, au plus enfoncé", string.Join(" | ", lus[0].Endroits.Select(e => $"{e.Numero} {e.Files} {e.Niveau} {e.EnfoncementMm} {e.Point.X} {string.Join(",", e.Objets.Select(o => $"{o.Fichier}#{o.Id}"))}")),
        "S-001 · 1/2 A-2 RDC 81 10,2 PRJ_CVC.rvt#702,PRJ_STR.rvt#501,PRJ_CVC.rvt#701 | S-001 · 2/2 B-2 R+1 10 15 PRJ_CVC.rvt#703,PRJ_STR.rvt#501");
}
string Refus(string chemin) { try { Suivi.Lire(chemin); return "lu"; } catch (InvalidDataException e) { return e.Message; } }
Verifier("un autre classeur est refusé", Refus(Classeur(true, ("Feuil1", [["a"]]))), "Ce classeur n'est pas un suivi des clashs : il manque les onglets Sujets et Détail.");
var pasExcel = Path.GetTempFileName();
Verifier("un fichier qui n'est pas un classeur est refusé", Refus(pasExcel), "Ce fichier n'est pas un classeur Excel (.xlsx) lisible.");

// --- Retrouver les clashs dans la maquette ouverte
// --- Seuls les réseaux à corriger sont copiés : chaque copie remplace son original, resté dans le lien
{
    Document Lot(string titre, params Element[] objets) => new() { Title = titre, Elements = [new Level { Id = new(1), Name = "RDC", ProjectElevation = 0 },
        new ElementType { Id = new(21), FamilyName = "Gaine rectangulaire", Name = "Acier galva" }, new ElementType { Id = new(22), FamilyName = "Canalisation", Name = "PVC" },
        new MEPSystemType { Id = new(51), Name = "Aller" }, new MEPSystemType { Id = new(52), Name = "Retour" },
        new ElementType { Id = new(28), FamilyName = "Isolation", Name = "19 mm" }, new ElementType { Id = new(29), FamilyName = "Coude", Name = "90" }, new ElementType { Id = new(30), FamilyName = "CVC_Coude embouti1", Name = "Standard" },
        new ElementType { Id = new(33), FamilyName = "CVC_Radiateur Eau", Name = "Type 22 - 350*800" }, new ElementType { Id = new(34), FamilyName = "1301_GCL_Radiateur Eau", Name = "Type 22 - 350*800" },
        new ElementType { Id = new(35), FamilyName = "Convecteur", Name = "Standard" }, .. objets] };
    // Un tube ou une gaine carrée, d'un bout à l'autre, parallèle à un axe.
    T Droit<T>(T e, long id, bool gaine, double x, double y, double z, double x2, double y2, double z2, double cote) where T : Element
    {
        Placer(e, id, gaine ? BuiltInCategory.OST_DuctCurves : BuiltInCategory.OST_PipeCurves, gaine ? "Gaine" : "Canalisation", gaine ? 21 : 22, Boite3(x, y, z, x2, y2, z2, cote));
        e.Location = new LocationCurve(new Line(Pt3(x, y, z), Pt3(x2, y2, z2)));
        e.Reglages[gaine ? BuiltInParameter.RBS_CURVE_WIDTH_PARAM : BuiltInParameter.RBS_PIPE_DIAMETER_PARAM] = new("Taille", cote / Pied);
        return e;
    }
    Solid Boite3(double x, double y, double z, double x2, double y2, double z2, double cote)
    {
        double X(double a, double b, double s) => a == b ? a + s * cote / 2 : s < 0 ? Math.Min(a, b) : Math.Max(a, b);
        return Pave(X(x, x2, -1), X(y, y2, -1), X(z, z2, -1), X(x, x2, 1) - X(x, x2, -1), X(y, y2, 1) - X(y, y2, -1), X(z, z2, 1) - X(z, z2, -1));
    }
    MEPCurve Gaine(long id, double y, double z, double x = 0, double x2 = 4, double cote = 0.3) => Droit(new MEPCurve(), id, true, x, y, z, x2, y, z, cote);
    MEPCurve Tube(long id, double x, double y, double z, double y2) => Droit(new MEPCurve(), id, false, x, y, z, x, y2, z, 0.1);
    Element Coude(long id, double x, double y, double z)
    {
        var e = new FamilyInstance { Location = new LocationPoint(Pt3(x, y, z)) };
        Placer(e, id, BuiltInCategory.OST_PipeFitting, "Raccords", 29, Pave(x - 0.05, y - 0.05, z - 0.05, 0.1, 0.1, 0.1));
        return e;
    }
    InsulationLiningBase Isolant(long id, long hote, double x, double y, double z, double y2)
    {
        var e = new InsulationLiningBase { HostElementId = new(hote) };
        Placer(e, id, BuiltInCategory.OST_PipeInsulations, "Isolations", 28, Boite3(x, y, z, x, y2, z, 0.14));
        return e;
    }
    (List<Maquette> Toutes, Resultat Resultat) Partiel(Element[] cvcLien, Element[] plbLien, Element[] copiesFaites, bool deuxColonnes = true, double descendu = 0)
    {
        var syn = Lot("PRJ_SYN", copiesFaites);
        syn.Elements.Add(new RevitLinkInstance { Id = new(31), Name = "PRJ_CVC_R25.rvt : 4 : a", Lien = Lot("PRJ_CVC_R25", cvcLien), Position = new() { Origin = Pt3(0, 0, -descendu) } });
        syn.Elements.Add(new RevitLinkInstance { Id = new(32), Name = "PRJ_PLB_R25.rvt : 5 : a", Lien = Lot("PRJ_PLB_R25", plbLien) });
        var toutes = Detection.Maquettes(syn).Chargees;
        var parties = Decoupage.Modes(toutes[0]).Find(m => m.Nom == "par nature d'objet").Parties?.Where(p => p.Lot != "").Select(m => (m, m.Lot)).ToList() ?? [(toutes[0], toutes[0].Lot == "" ? "CVC" : toutes[0].Lot)];
        var (cvcL, plbL) = ((toutes[1], "CVC"), (toutes[2], "PLB"));
        var r = Detection.Lancer(toutes, [.. parties, cvcL], deuxColonnes ? [.. parties, cvcL, plbL] : [cvcL, plbL], new Zone(-0.5, 3.25), 0.001, Lecture.Reperes(syn)["partage"], (_, _, _) => { });
        return (toutes, r);
    }
    string Paires(Resultat r) => string.Join(" ", r.Tests.SelectMany(t => t.Conflits.Select(c => $"{t.Nom}:{c.A.Element.Id.Value}/{c.B.Element.Id.Value}{(c.A.Copie ?? c.B.Copie) switch { { } d => "?" + d.Element.Id.Value, _ => "" }}")).OrderBy(x => x, StringComparer.Ordinal))
        + $" ({r.Remplaces} {r.Deplaces} {r.Incertains})";

    // Trois croisements. 1001 est copiée et descendue, 1002 est copiée sans bouger, 1003 n'est pas copiée.
    Element[] gaines = [Gaine(1001, 1, 2.5), Gaine(1002, 6, 2.5), Gaine(1003, 10, 2.5)], tubes = [Tube(2001, 2, 0, 2.5, 2), Tube(2002, 2, 5, 2.5, 7), Tube(2003, 2, 9, 2.5, 11)];
    var (_, fait) = Partiel(gaines, tubes, [Gaine(3001, 1, 2.1), Gaine(3002, 6, 2.5), Tube(3099, 3.5, 30, 2.5, 31)]);
    Verifier("copie déplacée, copie sur place, réseau non copié", Paires(fait), "CVC vs PLB:1003/2003 CVC vs PLB:3002/2002 (2 1 0)");
    Verifier("une copie n'est pas comparée à son lot dans le lien", string.Join(", ", fait.Tests.Select(t => t.Nom).Distinct()), "CVC vs PLB");
    Verifier("deux maquettes ne sont comparées qu'une fois", fait.Tests.Select(t => new HashSet<Maquette> { t.A, t.B }).Distinct(HashSet<Maquette>.CreateSetComparer()).Count(), fait.Tests.Count);
    // Les deux réseaux d'un clash sont copiés, un seul est déplacé.
    Verifier("les deux côtés copiés", Paires(Partiel(gaines, tubes, [Gaine(3002, 6, 2.5), Tube(3012, 2, 5, 2.9, 7)]).Resultat), "CVC vs PLB:1001/2001 CVC vs PLB:1003/2003 (2 1 0)");
    Verifier("les deux côtés copiés sans bouger : un seul clash", Paires(Partiel(gaines, tubes, [Gaine(3002, 6, 2.5), Tube(3012, 2, 5, 2.5, 7)]).Resultat), "CVC vs PLB:1001/2001 CVC vs PLB:1003/2003 CVC vs PLB:3002/3012 (2 0 0)");
    Verifier("la copie redimensionnée sur place remplace", Paires(Partiel([gaines[1]], [tubes[1]], [Gaine(3002, 6, 2.5, cote: 0.5), Tube(3099, 3.5, 30, 2.5, 31)]).Resultat), "CVC vs PLB:3002/2002 (1 0 0)");
    Verifier("la copie raccourcie remplace", Paires(Partiel([gaines[1]], [tubes[1]], [Gaine(3002, 6, 2.5, x2: 1.5), Tube(3099, 3.5, 30, 2.5, 31)]).Resultat), " (1 1 0)");
    Verifier("la copie sortie de la zone remplace", Paires(Partiel([gaines[1]], [tubes[1]], [Gaine(3002, 6, 3.7), Tube(3099, 3.5, 30, 2.5, 31)]).Resultat), " (1 1 0)");
    Verifier("le lien n'est pas à la même origine", Paires(Partiel([Gaine(1002, 6, 4.5)], [tubes[1]], [Gaine(3002, 6, 2.1), Tube(3099, 3.5, 30, 2.5, 31)], descendu: 2).Resultat), " (1 1 0)");
    Verifier("un tube coupé en deux remplace le tube entier", Paires(Partiel([gaines[1]], [tubes[1]], [Tube(3012, 2, 5, 2.5, 5.5), Tube(3013, 2, 6.5, 2.5, 7), Gaine(3099, 30, 2.5)]).Resultat), " (1 1 0)");
    // Aller et retour, identiques et côte à côte : la copie vient de l'un des deux, on ne sait pas lequel. Rien n'est caché.
    Element[] jumeaux = [Tube(2004, 2, 5, 2.5, 7), Tube(2005, 2.3, 5, 2.5, 7)];
    Verifier("copie ambiguë : le clash reste et le doute est signalé", Paires(Partiel([gaines[1]], jumeaux, [Tube(3014, 2.15, 5, 2.9, 7), Gaine(3099, 30, 2.5)]).Resultat), "CVC vs PLB:1002/2004?3014 CVC vs PLB:1002/2005?3014 (0 0 2)");
    Verifier("aller et retour copiés et déplacés ensemble", Paires(Partiel([gaines[1]], jumeaux, [Tube(3014, 2, 5, 2.9, 7), Tube(3015, 2.3, 5, 2.9, 7), Gaine(3099, 30, 2.5)]).Resultat), " (2 2 0)");
    Verifier("aller et retour copiés, déplacés chacun de son côté", Paires(Partiel([gaines[1]], jumeaux, [Tube(3014, 1.9, 5, 2.9, 7), Tube(3015, 2.6, 5, 2.1, 7), Gaine(3099, 30, 2.5)]).Resultat), " (2 2 0)");
    T Systeme<T>(T e, long id) where T : Element { e.Reglages[BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM] = new("Type de système", new ElementId(id)); return e; }
    Verifier("seul l'aller est copié : son système le dit", Paires(Partiel([gaines[1]], [Systeme(Tube(2004, 2, 5, 2.5, 7), 51), Systeme(Tube(2005, 2.3, 5, 2.5, 7), 52)],
        [Systeme(Tube(3014, 2.15, 5, 2.9, 7), 51), Gaine(3099, 30, 2.5)]).Resultat), "CVC vs PLB:1002/2005 (1 1 0)");
    Element[] trame = [Tube(2011, 2, 5, 2.5, 7), Tube(2012, 6, 5, 2.5, 7)];
    Verifier("la copie est peut-être celle d'un réseau identique plus loin", Paires(Partiel([gaines[1]], trame, [Tube(3021, 3.8, 5, 2.5, 7), Gaine(3099, 30, 2.5)]).Resultat), "CVC vs PLB:1002/2011?3021 CVC vs PLB:1002/3021 (0 0 1)");
    // Un coude identique à un autre, déplacé avec son tube : le déplacement du tube lève le doute.
    Element[] ligne = [Tube(2006, 2, 5, 2.5, 5.9), Coude(2007, 2, 6, 2.5), Coude(2008, 2, 6.12, 2.5)];
    Verifier("le raccord suit son tube", Paires(Partiel([gaines[1]], ligne, [Tube(3016, 2, 5, 2.1, 5.9), Coude(3017, 2, 6, 2.1), Gaine(3099, 30, 2.5)]).Resultat), "CVC vs PLB:1002/2008 (2 2 0)");
    // En collant, Revit renomme la famille (« Coude » devient « Coude1 ») ou prend celle de même usage déjà là. La taille, elle, ne change pas, à son écriture près.
    Element Raccord(long id, double x, double y, double z, long type, string taille)
    {
        var e = Coude(id, x, y, z); e.TypeId = new(type); e.Reglages[BuiltInParameter.RBS_CALCULATED_SIZE] = new("Taille", taille); return e;
    }
    Element[] coudes = [Raccord(2030, 2, 6, 2.5, 29, "100 mmø-100 mmø"), Raccord(2031, 2.4, 6.5, 2.5, 29, "100 mmø-100 mmø"), Raccord(2032, 3.1, 7, 2.5, 29, "100 mmø-100 mmø")];
    Verifier("raccords renommés : trois déplacements pareils suffisent", Paires(Partiel([gaines[1]], coudes, [Raccord(3030, 2, 6.13, 2.0, 30, "100ø-100ø"), Raccord(3031, 2.4, 6.63, 2.0, 30, "100ø-100ø"),
        Raccord(3032, 3.1, 7.13, 2.0, 30, "100ø-100ø"), Gaine(3099, 30, 2.5)]).Resultat), " (3 3 0)");
    Verifier("un raccord renommé seul : signalé", Paires(Partiel([gaines[1]], [coudes[0]], [Raccord(3030, 2, 6.13, 2.0, 30, "100ø-100ø"), Gaine(3099, 30, 2.5)]).Resultat), "CVC vs PLB:1002/2030?3030 (0 0 1)");
    Verifier("une autre taille : pas la copie", Paires(Partiel([gaines[1]], [coudes[0]], [Raccord(3030, 2, 6.13, 2.0, 30, "125ø-125ø"), Gaine(3099, 30, 2.5)]).Resultat), "CVC vs PLB:1002/2030 (0 0 0)");
    // Une rangée de raccords tous les 40 cm : décalée d'un cran ou sur place, on ne peut pas savoir.
    var rangee = Enumerable.Range(0, 8).Select(i => Raccord(2040 + i, 1 + 0.4 * i, 6, 2.5, 29, "100")).ToArray();
    Verifier("rangée régulière : rien d'écarté", Partiel([gaines[1]], rangee, [.. Enumerable.Range(0, 4).Select(i => Raccord(3040 + i, 1.2 + 0.4 * i, 6, 2.5, 30, "100")), Gaine(3099, 30, 2.5)]).Resultat.Remplaces, 0);
    Element renomme = Tube(3050, 2, 5, 2.1, 7); renomme.TypeId = new(29);
    Verifier("type de tuyau renommé", Paires(Partiel([gaines[1]], [tubes[1]], [renomme, Gaine(3099, 30, 2.5)]).Resultat), " (1 1 0)");
    // Deux tuyaux jumeaux de types différents, un seul copié. Revit lui a donné le nom de l'autre : on ne sait pas lequel c'est.
    var jumeau = Tube(2005, 2.3, 5, 2.5, 7); jumeau.TypeId = new(29);
    Verifier("le nom ne départage pas deux jumeaux", Paires(Partiel([gaines[1]], [Tube(2004, 2, 5, 2.5, 7), jumeau], [renomme, Gaine(3099, 30, 2.5)]).Resultat), "CVC vs PLB:1002/2004?3050 CVC vs PLB:1002/2005?3050 (0 0 2)");
    // Allongée des deux côtés et décalée : pas sûr, mais l'original est à 13 cm. Signalé, au lieu de compter les deux sans rien dire.
    var allongee = Partiel([gaines[1]], [tubes[1]], [Tube(3051, 2.13, 4.2, 2.5, 7.6), Gaine(3099, 30, 2.5)]).Resultat;
    Verifier("copie changée des deux côtés : signalée", Paires(allongee), "CVC vs PLB:1002/2002?3051 CVC vs PLB:1002/3051 (0 0 1)");
    Verifier("copies sans original", string.Join(" ", allongee.SansOriginal.Select(o => o.Element.Id.Value)), "3099");
    // Un appareil n'a pas de taille dans Revit. Si sa famille a changé de nom, reste son nom sans le préfixe du lot, ou son volume.
    Element Appareil(long id, double x, double y, double z, long type, double l = 0.2, double recul = 0)
    {
        var e = new FamilyInstance { Location = new LocationPoint(Pt3(x + recul, y, z)) }; // « recul » : la famille n'est pas posée par le même point
        Placer(e, id, BuiltInCategory.OST_MechanicalEquipment, "Equipement de génie climatique", (int)type, Pave(x - l / 2, y - 0.1, z - 0.1, l, 0.2, 0.2));
        return e;
    }
    Element[] chauffage = [gaines[1], Appareil(1060, 2, 5.3, 2.5, 33)];
    string Copie(params Element[] faites) => Paires(Partiel(chauffage, [tubes[1]], [.. faites, Tube(3099, 3.5, 30, 2.5, 31)]).Resultat);
    Verifier("appareil de même nom, déplacé avec sa gaine", Copie(Gaine(3002, 6, 2.1), Appareil(3060, 2, 5.3, 2.1, 33)), " (2 2 0)");
    Verifier("appareil renommé, déplacé avec sa gaine", Copie(Gaine(3002, 6, 2.1), Appareil(3060, 2, 5.3, 2.1, 34, l: 0.24)), " (2 2 0)");
    Verifier("appareil d'un tout autre nom, même volume", Copie(Gaine(3002, 6, 2.1), Appareil(3060, 2, 5.3, 2.1, 35)), " (2 2 0)");
    Verifier("appareil renommé, posé par un autre point", Copie(Gaine(3002, 6, 2.1), Appareil(3060, 2, 5.3, 2.1, 34, recul: 0.3)), " (2 2 0)");
    Verifier("appareil renommé seul : signalé", Copie(Appareil(3060, 2, 5.3, 2.1, 34)), "CVC vs PLB:1002/2002 CVC vs PLB:1060/2002?3060 (0 0 1)");
    Verifier("appareil d'un tout autre nom, seul : signalé", Copie(Appareil(3060, 2, 5.3, 2.1, 35)), "CVC vs PLB:1002/2002 CVC vs PLB:1060/2002?3060 (0 0 1)");
    Verifier("appareil renommé, pas déplacé comme sa gaine : signalé", Copie(Gaine(3002, 6, 2.1), Appareil(3060, 2, 5.3, 1.9, 34)), "CVC vs PLB:1060/2002?3060 (1 1 1)");
    Verifier("un autre appareil au même endroit : pas la copie", Copie(Gaine(3002, 6, 2.1), Appareil(3060, 2, 5.3, 2.1, 35, l: 0.24)), "CVC vs PLB:1060/2002 (1 1 0)");
    Verifier("deux appareils pareils, un seul copié", Paires(Partiel([.. chauffage, Appareil(1061, 2, 5.6, 2.5, 33)], [tubes[1]], [Gaine(3002, 6, 2.1), Appareil(3060, 2, 5.3, 2.1, 34), Tube(3099, 3.5, 30, 2.5, 31)]).Resultat), "CVC vs PLB:1061/2002 (2 2 0)");
    Verifier("appareil renommé, posé par un autre point, pas déplacé", Copie(Gaine(3002, 6, 2.1), Appareil(3060, 2, 5.3, 2.5, 34, recul: 0.3)), "CVC vs PLB:3060/2002 (2 2 0)");
    var tourne = Partiel(chauffage, [tubes[1]], [Gaine(3002, 6, 2.1), Appareil(3060, 2, 5.3, 2.1, 35), Tube(3099, 3.5, 30, 2.5, 31)]).Resultat;
    Verifier("l'écart d'un appareil renommé est dans le rapport", string.Join(" ", tourne.Liens.Select(l => $"{l.Original.Element.Id.Value}>{l.Original.Copie!.Element.Id.Value}:{l.Ecart * 1000:0}").OrderBy(x => x, StringComparer.Ordinal)), "1002>3002:400 1060>3060:400");
    // Le calorifuge suit son tuyau, sauf si la copie n'en a pas.
    Element[] isole = [Tube(2009, 2, 5, 2.5, 7), Isolant(2010, 2009, 2, 5, 2.5, 7)];
    Verifier("calorifuge copié avec son tuyau", Paires(Partiel([gaines[1]], isole, [Tube(3019, 2, 5, 2.0, 7), Isolant(3020, 3019, 2, 5, 2.0, 7), Gaine(3099, 30, 2.5)]).Resultat), " (2 2 0)");
    Verifier("calorifuge oublié dans la copie : signalé", Paires(Partiel([gaines[1]], isole, [Tube(3019, 2, 5, 2.0, 7), Gaine(3099, 30, 2.5)]).Resultat), "CVC vs PLB:1002/2010?3019 (1 1 1)");
    // Copies cochées seulement dans « Réseau » : la copie 3012 n'est pas comparée à la copie 3002, donc l'original de l'une garde le clash avec l'autre.
    Verifier("un original n'est écarté que si sa copie est comparée à sa place", Paires(Partiel([gaines[1]], [tubes[1]], [Gaine(3002, 6, 2.5), Tube(3012, 2, 5, 2.5, 7)], deuxColonnes: false).Resultat).Contains("3002/2002"), true);

    var (toutes, _) = Partiel(gaines, tubes, [Gaine(3001, 1, 2.1), Tube(3012, 2, 5, 2.9, 7)]);
    var copiees = Decoupage.Modes(toutes[0]).Find(m => m.Nom == "par nature d'objet").Parties.Select(m => (m, m.Lot)).ToList();
    (Maquette, string)[] liensCvcPlb = [(toutes[1], "CVC"), (toutes[2], "PLB")];
    Verifier("conseil : copies seules", Decoupage.Conseil(copiees, copiees, true, []).Alerte, true);
    Verifier("conseil : copies seules, sans aucun lien", Decoupage.Conseil(copiees, copiees, false, []), ("", false));
    Verifier("conseil : la copie et le lien n'ont pas le même nom de lot", Decoupage.Conseil([(copiees[0].m, "SYN_CVC"), .. liensCvcPlb], [(copiees[0].m, "SYN_CVC"), .. liensCvcPlb], true, []).Texte.Contains("n'a le lot SYN_CVC."), true);
    Verifier("conseil : copies dans une seule colonne", Decoupage.Conseil(copiees, [.. liensCvcPlb], true, []).Alerte, true);
    Verifier("conseil : ligne vide à ce niveau", Decoupage.Conseil([copiees[0]], [liensCvcPlb[1]], true, [copiees[0].m]), ("ATTENTION : aucun objet à ce niveau dans « Maquette ouverte : gaines et équipements de CVC ». Cette ligne ne contrôle rien : coches-en une autre.", true));
    Verifier("objets par niveau", $"{Detection.Compter(Detection.Boites(copiees[0].m), new Zone(-0.5, 3.25))} {Detection.Compter(Detection.Boites(copiees[0].m), new Zone(3, 6))}", "1 0");
    Verifier("conseil : tout est coché", Decoupage.Conseil([.. copiees, liensCvcPlb[0]], [.. copiees, .. liensCvcPlb], true, []), ("CVC, PLB : tes copies remplacent leur original du lien.", false));

    var rapportPartiel = args.Length > 4 ? args[4] : Path.Combine(Path.GetTempPath(), "clashs-partiel.xml");
    var avecDoute = Partiel([.. gaines], [.. tubes, Tube(2004, 3, 9, 2.5, 11), Tube(2005, 3.3, 9, 2.5, 11)], [Gaine(3001, 1, 2.1), Gaine(3002, 6, 2.5), Tube(3014, 3.15, 9, 2.9, 11)]).Resultat;
    Rapport.Ecrire(rapportPartiel, "PRJ_SYN", avecDoute, new Zone(-0.5, 3.25), 0.001, new Repere(new P(), new P(1, 0, 0), new P(0, 1, 0)));
    var lu = System.Xml.Linq.XDocument.Load(rapportPartiel);
    Verifier("rapport : copies", $"{new System.Xml.Linq.XElement("copies", lu.Root!.Element("copies")!.Attributes())} {string.Join(" ", lu.Descendants("clashobject").Select(o => (string?)o.Attribute("copie")).Where(a => a != null))}", "<copies remplaces=\"2\" deplaces=\"1\" incertains=\"3\" sans_original=\"0\" /> 3014 3014 3014");
    Verifier("rapport : chaque copie et son original", string.Join(" ", lu.Descendants("copie").OrderBy(c => (int)c.Attribute("original")!).Select(c => $"{(string?)c.Attribute("original")}>{(string?)c.Attribute("id")}:{(string?)c.Attribute("sur")}:{(string?)c.Attribute("ecart_mm")}").Take(3)), "1001>3001:oui:400 1002>3002:oui:0 2003>3014:non:1218");
}

var place = new Localisation(ensemble);
Endroit Noter(Conflit c, P? decalage = null) => new() { Point = Lecture.Reperes(copie)["partage"].Placer(c.Contact.Point) + (decalage ?? new P()),
    Objets = [("PRJ_SYN_paul.rvt", c.A.Element.Id.Value), (c.B.Maquette.Ouverte ? "PRJ_SYN_paul.rvt" : "PRJ_STR_R11.rvt", c.B.Element.Id.Value)] };
var conflits = dansCopie.Tests.SelectMany(t => t.Conflits).ToList();
var endroits = conflits.Select(c => Noter(c)).ToList();
var (juste, bons, verifiables) = place.Caler(endroits);
Verifier("clashs à leur place, coordonnées partagées", $"{juste} {bons}/{verifiables} {endroits.Zip(conflits, (e, c) => (e.Place - c.Contact.Point).Norme).All(d => d < 0.001)}", "True 4/4 True");
Verifier("suivi d'un autre projet : rien n'est posé", place.Caler(conflits.Select(c => Noter(c, new P(300, 0, 0))).ToList()), (false, 0, 4));
Verifier("suivi sans aucun objet connu", place.Caler([new Endroit { Point = new(1, 2, 3), Objets = [("PRJ_SYN.rvt", 123456)] }]), (false, 0, 0));
string Choix(Endroit e) => string.Join(" ", place.Reseaux(e).Select(x => x.Id.Value).OrderBy(i => i));
Verifier("réseaux d'un clash avec la structure", Choix(endroits[3]), "801");
Verifier("les deux réseaux en conflit", Choix(endroits[2]), "801 804");
var cable = copie.Elements.Find(e => e.Id.Value == 804)!;
cable.Forme = () => [Pave(9, 9, 1.3, 0.3, 0.5, 0.1)];
Verifier("réseau déjà déplacé : toujours sélectionné", Choix(endroits[2]), "801 804");
endroits[2].Objets = [("PRJ_CVC_R25.rvt", 804), ("PRJ_ELE_R03.rvt", 99)];
Verifier("ID d'un ancien fichier : retrouvé par la position, pas par l'ID", Choix(endroits[2]), "801");
// Un lien « PRJ_SYN_ARC » ressemble à la maquette ouverte « PRJ_SYN » : le même ID y désigne un autre objet.
var voisin = new Localisation([ensemble[0], new Maquette(structure, "PRJ_SYN_ARC.rvt : 7 : a", new Transform())]);
Verifier("nom exact d'abord", $"[{string.Join(" ", voisin.Reseaux(new Endroit { Place = new(50, 50, 50), Objets = [("PRJ_SYN_ARC.rvt", 801)] }).Select(x => x.Id.Value))}] {voisin.Reseaux(new Endroit { Objets = [("PRJ_SYN.rvt", 801)] }).Count}", "[] 1");
if (args.Length > 3 && args[3] != "")
{
    var vrai = Suivi.Lire(args[3]).SelectMany(s => s.Endroits).ToList();
    var resultat3 = place.Caler(vrai);
    Verifier("vrai suivi écrit par tri_clash.py", $"{resultat3} {string.Join(" ", vrai.Select(e => $"{e.Numero}:{Choix(e)}"))}", "(True, 3, 3) S-001:801 803 805 S-002:801 804 S-003:801");
}

var souvenir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "clashs.txt");
Memoire.Ecrire(souvenir, [["1", "0", "CVC", "PRJ_CVC_R25"], ["0", "1", "STR", "PRJ_STR_R12"]]);
Memoire.Ecrire(souvenir, [["0", "1", "CVC", "PRJ_CVC_R26"]]);
Verifier("choix retenus", string.Join(" | ", Memoire.Lire(souvenir).Select(l => string.Join(" ", l))), "0 1 CVC PRJ_CVC_R26 | 0 1 STR PRJ_STR_R12");
Verifier("un réservoir n'est pas une réservation", $"{Reservations.Est(new FamilyInstance { Symbol = new() { FamilyName = "CVC_Réservoir 500L" } })} {Reservations.Est(new FamilyInstance { Symbol = new() { FamilyName = "Réservation ronde" } })}", "False True");
return erreurs;
