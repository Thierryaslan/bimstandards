using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SyntheseTrous;

var erreurs = 0;
void Verifier(string quoi, object? obtenu, object? attendu)
{
    var ok = Equals(obtenu, attendu);
    if (!ok) erreurs++;
    Console.WriteLine($"{(ok ? "ok    " : "ERREUR")} {quoi}" + (ok ? "" : $"\n   obtenu  {obtenu}\n   attendu {attendu}"));
}

// --- formes : un contour extrudé, avec des trous éventuels, posé où l'on veut
Maillage Extruder(List<(double U, double V)> contour, double w0, double w1, Func<double, double, double, P> placer)
{
    var n = contour.Count;
    var s = contour.Select(p => placer(p.U, p.V, w0)).Concat(contour.Select(p => placer(p.U, p.V, w1))).ToArray();
    var t = new List<int>();
    for (var i = 0; i < n; i++)
    {
        var j = (i + 1) % n;
        t.AddRange([i, j, n + j, i, n + j, n + i]);
        if (i > 0 && i < n - 1) t.AddRange([0, i + 1, i, n, n + i, n + i + 1]);
    }
    return new Maillage(s, [.. t], true);
}
Maillage Reunir(params Maillage[] parties)
{
    var s = new List<P>(); var t = new List<int>();
    foreach (var m in parties) { t.AddRange(m.Triangles.Select(i => i + s.Count)); s.AddRange(m.Sommets); }
    return new Maillage([.. s], [.. t], true);
}
List<(double, double)> Rect(double u, double v, double l, double h) => [(u, v), (u + l, v), (u + l, v + h), (u, v + h)];
List<(double, double)> Rond(double u, double v, double r, int n = 24) => Enumerable.Range(0, n).Select(i => (u + r * Math.Cos(2 * Math.PI * i / n), v + r * Math.Sin(2 * Math.PI * i / n))).ToList();
P SelonY(double u, double v, double w) => new(u, w, v);          // traverse un mur dessiné le long de X
P SelonX(double u, double v, double w) => new(w, u, v);
Maillage Boite(double x, double y, double z, double l, double p, double h) => Extruder(Rect(x, y, l, p), z, z + h, (u, v, w) => new(u, v, w));
/// Un cadre plein autour d'un trou rectangulaire, d'un seul tenant (sans faces cachées).
Maillage Perce(double l, double h, double u, double v, double tl, double th, double e)
{
    double[] us = [0, u, u + tl, l], vs = [0, v, v + th, h];
    var s = new List<P>(); var t = new List<int>();
    int S(int i, int j, int k) => i + 4 * j + 16 * k;
    foreach (var w in new[] { 0, e }) foreach (var b in vs) foreach (var a in us) s.Add(new P(a, w, b));
    void Quad(int a, int b, int c, int d) => t.AddRange([a, b, c, a, c, d]);
    for (var i = 0; i < 3; i++) for (var j = 0; j < 3; j++)
        if (i != 1 || j != 1) { Quad(S(i, j, 0), S(i + 1, j, 0), S(i + 1, j + 1, 0), S(i, j + 1, 0)); Quad(S(i, j, 1), S(i, j + 1, 1), S(i + 1, j + 1, 1), S(i + 1, j, 1)); }
    for (var i = 0; i < 3; i++) { Quad(S(i, 0, 0), S(i, 0, 1), S(i + 1, 0, 1), S(i + 1, 0, 0)); Quad(S(i, 3, 0), S(i + 1, 3, 0), S(i + 1, 3, 1), S(i, 3, 1));
                                  Quad(S(0, i, 0), S(0, i + 1, 0), S(0, i + 1, 1), S(0, i, 1)); Quad(S(3, i, 0), S(3, i, 1), S(3, i + 1, 1), S(3, i + 1, 0)); }
    Quad(S(1, 1, 0), S(2, 1, 0), S(2, 1, 1), S(1, 1, 1)); Quad(S(1, 2, 0), S(1, 2, 1), S(2, 2, 1), S(2, 2, 0));
    Quad(S(1, 1, 0), S(1, 1, 1), S(1, 2, 1), S(1, 2, 0)); Quad(S(2, 1, 0), S(2, 2, 0), S(2, 2, 1), S(2, 1, 1));
    return new Maillage([.. s], [.. t], true);
}
string Mm(double m) => Math.Round(m * 1000).ToString();
string Pt(P p) => $"{p.X:0.00} {p.Y:0.00} {p.Z:0.00}";
string Decrire(Maillage reseau, Maillage paroi)
{
    var c = Collision.Comparer(reseau, paroi, 0.001);
    if (c == null) return "rien";
    var t = Collision.Traverser(reseau, paroi, c);
    return $"{t.Etat}, {t.Forme} {t.LargeurMm}x{t.HauteurMm}, axe {Pt(t.Axe)}, enfoncé {Mm(c.Profondeur)}";
}
System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;

var mur = Boite(0, 0, 0, 8, 0.2, 3);
Maillage Tube(double x, double z, double r, double y0 = -1, double y1 = 1) => Extruder(Rond(x, z, r), y0, y1, SelonY);

// --- conflit ou pas
Verifier("tube qui traverse un mur", Decrire(Tube(2, 1.5, 0.05), mur), "oui, rond 100x100, axe 2.00 0.10 1.50, enfoncé 99"); // entre deux plats d'un tube à 24 facettes
Verifier("gaine rectangulaire", Decrire(Extruder(Rect(3, 1, 0.5, 0.3), -1, 1, SelonY), mur), "oui, rectangulaire 500x300, axe 3.25 0.10 1.15, enfoncé 200");
Verifier("tube à côté du mur", Decrire(Tube(2, 1.5, 0.05, 0.3, 1), mur), "rien");
Verifier("tube posé contre le mur", Decrire(Tube(2, 1.5, 0.05, 0.2, 1), mur), "rien");
Verifier("tube enfoncé de 0,5 mm", Decrire(Tube(2, 1.5, 0.05, 0.1995, 1), mur), "rien");
Verifier("tube arrêté dans le mur", Decrire(Tube(2, 1.5, 0.05, 0.12, 1), mur), "non, rond 100x100, axe 2.00 0.16 1.50, enfoncé 80");
Verifier("gaine qui frôle le mur sur 25 mm", Decrire(Extruder(Rect(0.175, 1, 0.4, 0.3), 1, 4, SelonX), mur).Split(',')[0] + Mm(Collision.Comparer(Extruder(Rect(0.175, 1, 0.4, 0.3), 1, 4, SelonX), mur, 0.001)!.Profondeur), "non25");
Verifier("objet noyé dans le mur", Decrire(Boite(4, 0.05, 1, 0.1, 0.08, 0.1), mur), "non, rectangulaire 100x100, axe 4.05 0.09 1.05, enfoncé 80");
Verifier("mur entier dans un gros objet", Collision.Comparer(Boite(-1, -1, -1, 10, 3, 5), mur, 0.001)?.Profondeur.ToString("0.0"), "0.2");
Verifier("deux fois le même objet", Mm(Collision.Comparer(mur, Boite(0, 0, 0, 8, 0.2, 3), 0.001)!.Profondeur), "200");
Verifier("deux tubes qui se croisent de 10 mm", Mm(Collision.Comparer(Tube(2, 1.5, 0.05), Extruder(Rond(0, 1.59, 0.05), 1, 3, SelonX), 0.001)!.Profondeur), "10");
Verifier("deux tubes qui se croisent à 10 mm près", Collision.Comparer(Tube(2, 1.5, 0.05), Extruder(Rond(0, 1.61, 0.05), 1, 3, SelonX), 0.001), null);

// --- trous
var perce = Perce(8, 3, 3, 1, 0.6, 0.4, 0.2);
Verifier("gaine qui passe dans son trou", Decrire(Extruder(Rect(3.05, 1.05, 0.5, 0.3), -1, 1, SelonY), perce), "rien");
Verifier("gaine décalée de 30 mm dans son trou", Decrire(Extruder(Rect(3.13, 1.05, 0.5, 0.3), -1, 1, SelonY), perce), "en partie, rectangulaire 500x300, axe 3.38 0.10 1.20, enfoncé 30");
Verifier("trou trop petit tout autour", Decrire(Extruder(Rect(2.95, 0.95, 0.7, 0.5), -1, 1, SelonY), perce), "oui, rectangulaire 700x500, axe 3.30 0.10 1.20, enfoncé 200");
Verifier("le point est dans la matière, pas dans le trou", Collision.Contient(perce, Collision.Comparer(Extruder(Rect(2.95, 0.95, 0.7, 0.5), -1, 1, SelonY), perce, 0.001)!.Point), true);
Verifier("dalle et colonne", Decrire(Extruder(Rond(2, 1, 0.08), -1, 1, (u, v, w) => new(u, v, w)), Boite(0, 0, 0, 6, 5, 0.25)), "oui, rond 160x160, axe 2.00 1.00 0.13, enfoncé 159");

// --- formes moins simples
var isolant = Reunir(Extruder(Rond(2, 1.5, 0.08), -1, 1, SelonY), new Func<Maillage>(() => { var m = Extruder(Rond(2, 1.5, 0.05), -1, 1, SelonY); return m; })());
Verifier("calorifuge creux", Decrire(isolant, mur).Split(", enf")[0], "oui, rond 160x160, axe 2.00 0.10 1.50");
List<(double, double)> u = [(2, 1), (2.5, 1), (2.5, 1.06), (2.498, 1.06), (2.498, 1.002), (2.002, 1.002), (2.002, 1.06), (2, 1.06)];
var chemin = new Maillage(Extruder(u, -1, 1, SelonY).Sommets, [.. Enumerable.Range(0, 8).SelectMany(i => { var j = (i + 1) % 8; return new[] { i, j, 8 + j, i, 8 + j, 8 + i }; }),
    .. new[] { (0, 1, 4), (0, 4, 5), (1, 2, 3), (1, 3, 4), (0, 5, 6), (0, 6, 7) }.SelectMany(t => new[] { t.Item1, t.Item3, t.Item2, 8 + t.Item1, 8 + t.Item2, 8 + t.Item3 })], true);
Verifier("chemin de câbles en U", Decrire(chemin, mur).Split(", enf")[0], "oui, rectangulaire 500x60, axe 2.25 0.10 1.03");
double c45 = Math.Sqrt(0.5);
var biais = Extruder(Rond(0, 0, 0.05), -2, 2, (a, b, w) => new P(2 + a * c45 + w * c45, 0.1 - a * c45 + w * c45, 1.5 + b));
Verifier("tube en biais à 45° : largeur = 100 x racine(2) + 200", Decrire(biais, mur).Split(", enf")[0], "oui, autre 341x100, axe 2.00 0.10 1.50");
P Tourner(P p) => new(100 + p.X * Math.Cos(0.7) - p.Y * Math.Sin(0.7), -50 + p.X * Math.Sin(0.7) + p.Y * Math.Cos(0.7), p.Z + 49.6);
Maillage Tourne(Maillage m) => new(m.Sommets.Select(Tourner).ToArray(), m.Triangles, true);
Verifier("bâtiment tourné", Decrire(Tourne(Tube(2, 1.5, 0.05)), Tourne(mur)), $"oui, rond 100x100, axe {Pt(Tourner(new(2, 0.1, 1.5)))}, enfoncé 99");
var arc = Extruder([.. Enumerable.Range(0, 41).Select(i => (5.2 * Math.Cos(i * Math.PI / 40), 5.2 * Math.Sin(i * Math.PI / 40))), .. Enumerable.Range(0, 41).Reverse().Select(i => (5 * Math.Cos(i * Math.PI / 40), 5 * Math.Sin(i * Math.PI / 40)))], 0, 3, (a, b, w) => new(a, b, w));
var courbe = new Maillage(arc.Sommets, [.. Enumerable.Range(0, 82).SelectMany(i => { var j = (i + 1) % 82; return new[] { i, j, 82 + j, i, 82 + j, 82 + i }; }),
    .. Enumerable.Range(0, 40).SelectMany(i => { int a = i, b = i + 1, c = 80 - i, d = 81 - i; return new[] { a, c, b, a, d, c, 82 + a, 82 + b, 82 + c, 82 + a, 82 + c, 82 + d }; })], true);
Verifier("voile courbe", Decrire(Extruder(Rond(0, 1.5, 0.05), 4, 6, SelonY), courbe).Split(", enf")[0], "oui, rond 100x100, axe 0.00 5.10 1.50");
Verifier("mur en deux couches", Decrire(Tube(2, 1.5, 0.05), Reunir(Boite(0, 0, 0, 8, 0.15, 3), Boite(0, 0.15, 0, 8, 0.05, 3))).Split(", enf")[0], "oui, rond 100x100, axe 2.00 0.10 1.50");
Verifier("la même chose, arrêté dans la seconde couche", Decrire(Tube(2, 1.5, 0.05, -1, 0.17), Reunir(Boite(0, 0, 0, 8, 0.15, 3), Boite(0, 0.15, 0, 8, 0.05, 3))).Split(',')[0], "non");

// --- deux gaines bout à bout dans l'épaisseur du mur
Passage Moitie(double y0, double y1, double x = 2) { var t = Tube(x, 1.5, 0.05, y0, y1); return Collision.Traverser(t, mur, Collision.Comparer(t, mur, 0.001)!); }
string Ensemble(params Passage[] p) { Collision.Raccorder(p); return string.Join(" ", p.Select(q => q.Etat)); }
Verifier("deux moitiés raccordées dans le mur", Ensemble(Moitie(-1, 0.1), Moitie(0.1, 1)), "oui oui");
Verifier("deux moitiés pas en face", Ensemble(Moitie(-1, 0.1), Moitie(0.1, 1, 3)), "non non");
Verifier("deux arrêts du même côté", Ensemble(Moitie(-1, 0.05), Moitie(-1, 0.1)), "non non");

// --- au hasard : la profondeur et la présence d'un conflit, comparées à un calcul indépendant par échantillons
var hasard = new Random(7);
double Au(double a, double b) => a + (b - a) * hasard.NextDouble();
int essais = 0, faux = 0, conflits = 0;
for (; essais < 1500; essais++)
{
    P O() { double a = Au(0, 6.28), b = Math.Acos(Au(-1, 1)); return new(Math.Sin(b) * Math.Cos(a), Math.Sin(b) * Math.Sin(a), Math.Cos(b)); }
    (Maillage M, Func<P, double, bool> Dans) Forme()
    {
        P w = O(), x = w.Vectoriel(Math.Abs(w.Z) < 0.9 ? new P(0, 0, 1) : new P(1, 0, 0)).Unitaire, y = w.Vectoriel(x), o = new(Au(-0.3, 0.3), Au(-0.3, 0.3), Au(-0.3, 0.3));
        double l = Au(0.1, 0.5), h = Au(0.1, 0.5), e = Au(0.1, 0.8);
        return (Extruder(Rect(-l / 2, -h / 2, l, h), -e / 2, e / 2, (a, b, c) => o + x * a + y * b + w * c),
                (p, jeu) => { var d = p - o; return Math.Abs(d.Scalaire(x)) <= l / 2 + jeu && Math.Abs(d.Scalaire(y)) <= h / 2 + jeu && Math.Abs(d.Scalaire(w)) <= e / 2 + jeu; });
    }
    var (a, dansA) = Forme(); var (b, dansB) = Forme();
    var c = Collision.Comparer(a, b, 0.001);
    if (c != null) conflits++;
    var communs = new List<P>();
    for (var i = 0; i < 20000; i++)
    {
        var p = new P(Au(Math.Max(a.Min.X, b.Min.X), Math.Min(a.Max.X, b.Max.X)), Au(Math.Max(a.Min.Y, b.Min.Y), Math.Min(a.Max.Y, b.Max.Y)), Au(Math.Max(a.Min.Z, b.Min.Z), Math.Min(a.Max.Z, b.Max.Z)));
        if (dansA(p, 0) && dansB(p, 0)) communs.Add(p);
    }
    bool bon;
    if (c == null) bon = communs.Count < 5;
    else
    {
        // Tous les points communs doivent être dans la boîte de la région trouvée, et la remplir presque.
        var (min, max) = Maillage.Boite(c.Region);
        bon = dansA(c.Point, 0) && dansB(c.Point, 0) && communs.All(p => p.X >= min.X - 1e-6 && p.X <= max.X + 1e-6 && p.Y >= min.Y - 1e-6 && p.Y <= max.Y + 1e-6 && p.Z >= min.Z - 1e-6 && p.Z <= max.Z + 1e-6);
        if (communs.Count > 2000) { var (m, x) = Maillage.Boite(communs); bon &= (max - min - (x - m)).Norme < 0.3 * (max - min).Norme; }
        bon &= c.Region.All(p => dansA(p, 1e-6) && dansB(p, 1e-6));
    }
    if (!bon) faux++;
}
Verifier($"{essais} paires au hasard, dont {conflits} en conflit : désaccords", faux, 0);

var chrono = Stopwatch.StartNew();
var tubes = Enumerable.Range(0, 200).Select(i => Tube(0.1 + i * 0.035, 1.5, 0.05)).ToList();
var total = 0;
for (var i = 0; i < 50; i++) total += tubes.AsParallel().Count(t => Collision.Comparer(t, perce, 0.001) is { } c && Collision.Traverser(t, perce, c).Etat != Passage.Non);
Console.WriteLine($"       {200 * 50} tubes contre un mur : {chrono.Elapsed.TotalSeconds:0.00} s, {total} traversées");
return erreurs;
