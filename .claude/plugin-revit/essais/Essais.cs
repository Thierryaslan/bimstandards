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
return erreurs;
