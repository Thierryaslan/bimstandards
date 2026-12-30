using System;
using System.Collections.Generic;
using System.Linq;

namespace SyntheseTrous
{
    /// <summary>La forme d'un objet, découpée en triangles, en mètres.</summary>
    public sealed class Maillage
    {
        public readonly P[] Sommets, Normales; // les normales ne sont pas unitaires : leur longueur est le double de l'aire
        public readonly int[] Triangles;
        public readonly bool Ferme;            // un volume, et non une simple surface
        public readonly P Min, Max;
        readonly Lazy<(P Direction, double Part)> principale;

        public Maillage(P[] sommets, int[] triangles, bool ferme)
        {
            (Sommets, Triangles, Ferme) = (sommets, triangles, ferme);
            Normales = new P[triangles.Length / 3];
            for (var i = 0; i < Normales.Length; i++)
                Normales[i] = (Sommet(i, 1) - Sommet(i, 0)).Vectoriel(Sommet(i, 2) - Sommet(i, 0));
            (Min, Max) = Boite(sommets);
            principale = new(Orienter);
        }

        public P Sommet(int triangle, int rang) => Sommets[Triangles[3 * triangle + rang]];

        public static (P Min, P Max) Boite(IEnumerable<P> points)
        {
            double x0 = double.MaxValue, y0 = x0, z0 = x0, x1 = double.MinValue, y1 = x1, z1 = x1;
            foreach (var p in points)
            {
                if (p.X < x0) x0 = p.X; if (p.X > x1) x1 = p.X;
                if (p.Y < y0) y0 = p.Y; if (p.Y > y1) y1 = p.Y;
                if (p.Z < z0) z0 = p.Z; if (p.Z > z1) z1 = p.Z;
            }
            return (new P(x0, y0, z0), new P(x1, y1, z1));
        }

        /// <summary>Direction des deux grandes faces, et la part de la surface totale qu'elles représentent.</summary>
        public (P Direction, double Part) Principale => principale.Value;

        (P, double) Orienter()
        {
            var groupes = new List<(P Direction, double Aire)>();
            double total = 0;
            foreach (var n in Normales)
            {
                var aire = n.Norme;
                if (aire < 1e-12) continue;
                total += aire;
                var u = n * (1 / aire);
                var g = groupes.FindIndex(x => Math.Abs(x.Direction.Scalaire(u)) > 0.95);
                if (g < 0) groupes.Add((u, aire)); else groupes[g] = (groupes[g].Direction, groupes[g].Aire + aire);
            }
            if (groupes.Count == 0) return (new P(0, 0, 1), 0);
            var (direction, a) = groupes.OrderByDescending(g => g.Aire).First();
            return (direction, a / total);
        }
    }

    /// <summary>Ce que deux objets ont en commun.</summary>
    public sealed class Contact
    {
        public P Point;                     // dans la matière des deux objets
        public double Profondeur;           // plus petite épaisseur de la partie commune
        public List<P> Region = [];         // les coins de la partie commune
        public List<P> NormalesB = [];      // faces du second objet qui sont touchées
    }

    /// <summary>Comment un réseau passe dans une paroi.</summary>
    public sealed class Passage
    {
        public const string Oui = "oui", EnPartie = "en partie", Non = "non";
        public string Etat = Non;           // « en partie » : il dépasse sur le côté d'un trou ou d'un bord
        public string Forme = "";
        public int LargeurMm, HauteurMm;    // place qu'il occupe dans la paroi, vue de face, sans jeu
        public P Axe;                       // centre de cette place
        public P Direction;                 // perpendiculaire à la paroi
        public double De, A, Face1, Face2;  // partie occupée et faces de la paroi, le long de cette direction
    }

    /// <summary>Calcule les conflits à partir des triangles, sans rien demander à Revit.</summary>
    public static class Collision
    {
        const double Contact = 1e-7;
        static readonly P[] Rayons = [new P(0.8017, 0.2673, 0.5345), new P(-0.3714, 0.7428, 0.5571), new P(0.1961, -0.5883, 0.7845), new P(-0.6271, -0.4703, -0.6209)];

        /// <summary>Null si les objets ne se touchent pas, ou s'enfoncent de moins que la tolérance.</summary>
        public static Contact? Comparer(Maillage a, Maillage b, double tolerance)
        {
            P min = new(Math.Max(a.Min.X, b.Min.X), Math.Max(a.Min.Y, b.Min.Y), Math.Max(a.Min.Z, b.Min.Z));
            P max = new(Math.Min(a.Max.X, b.Max.X), Math.Min(a.Max.Y, b.Max.Y), Math.Min(a.Max.Z, b.Max.Z));
            if (max.X - min.X < -Contact || max.Y - min.Y < -Contact || max.Z - min.Z < -Contact) return null;
            // La partie commune tient dans cette boîte : si elle est plus fine que la tolérance, ce n'est pas un conflit.
            if (Math.Min(max.X - min.X, Math.Min(max.Y - min.Y, max.Z - min.Z)) < tolerance) return null;

            var region = new List<P>();
            var touchees = new List<P>[] { [], [] };
            int[] ta = Proches(a, min, max), tb = Proches(b, min, max);
            var boites = tb.Select(j => Maillage.Boite([b.Sommet(j, 0), b.Sommet(j, 1), b.Sommet(j, 2)])).ToArray();
            foreach (var i in ta)
            {
                P p0 = a.Sommet(i, 0), p1 = a.Sommet(i, 1), p2 = a.Sommet(i, 2);
                var (bas, haut) = Maillage.Boite([p0, p1, p2]);
                for (var k = 0; k < tb.Length; k++)
                {
                    if (!SeTouchent(bas, haut, boites[k].Min, boites[k].Max)) continue;
                    var j = tb[k];
                    P q0 = b.Sommet(j, 0), q1 = b.Sommet(j, 1), q2 = b.Sommet(j, 2);
                    var avant = region.Count;
                    Couper(p0, p1, q0, q1, q2, b.Normales[j], region); Couper(p1, p2, q0, q1, q2, b.Normales[j], region);
                    Couper(p2, p0, q0, q1, q2, b.Normales[j], region); Couper(q0, q1, p0, p1, p2, a.Normales[i], region);
                    Couper(q1, q2, p0, p1, p2, a.Normales[i], region); Couper(q2, q0, p0, p1, p2, a.Normales[i], region);
                    if (region.Count == avant) continue;
                    Noter(touchees[0], a.Normales[i]);
                    Noter(touchees[1], b.Normales[j]);
                }
            }
            Interieurs(a, b, min, max, region);
            Interieurs(b, a, min, max, region);
            if (region.Count == 0) return null;

            var directions = new List<P> { new(1, 0, 0), new(0, 1, 0), new(0, 0, 1) };
            foreach (var n in touchees[0].Concat(touchees[1])) Noter(directions, n);
            if (touchees[1].Count == 0) // l'un est entièrement dans l'autre
                foreach (var n in a.Normales.Concat(b.Normales)) Noter(directions, n);
            var profondeur = directions.Min(d => Etendue(region, d));
            if (profondeur < tolerance) return null;
            return new Contact { Region = region, Profondeur = profondeur, NormalesB = touchees[1], Point = DansLaMatiere(a, b, region) };
        }

        static double Etendue(List<P> points, P axe)
        {
            double min = double.MaxValue, max = double.MinValue;
            foreach (var p in points)
            {
                var v = p.Scalaire(axe);
                if (v < min) min = v; if (v > max) max = v;
            }
            return max - min;
        }

        static void Noter(List<P> directions, P normale)
        {
            var longueur = normale.Norme;
            if (longueur < 1e-12 || directions.Count >= 100) return;
            var n = normale * (1 / longueur);
            foreach (var d in directions) if (Math.Abs(d.Scalaire(n)) > 0.9999) return;
            directions.Add(n);
        }

        static bool SeTouchent(P min1, P max1, P min2, P max2) =>
            min1.X <= max2.X + Contact && min2.X <= max1.X + Contact && min1.Y <= max2.Y + Contact && min2.Y <= max1.Y + Contact
            && min1.Z <= max2.Z + Contact && min2.Z <= max1.Z + Contact;

        static int[] Proches(Maillage m, P min, P max) => Enumerable.Range(0, m.Normales.Length).Where(i =>
        {
            var (bas, haut) = Maillage.Boite([m.Sommet(i, 0), m.Sommet(i, 1), m.Sommet(i, 2)]);
            return SeTouchent(bas, haut, min, max);
        }).ToArray();

        /// <summary>Distance, dans le plan du triangle, au côté dont le point est le plus à l'extérieur. Positive à l'intérieur.</summary>
        static double Marge(P x, P a, P b, P c, P normale, double longueur)
        {
            double Cote(P p, P q)
            {
                var cote = q - p;
                var l = cote.Norme;
                return l < 1e-12 ? double.MaxValue : cote.Vectoriel(x - p).Scalaire(normale) / longueur / l;
            }
            return Math.Min(Cote(a, b), Math.Min(Cote(b, c), Cote(c, a)));
        }

        static void Couper(P p, P q, P a, P b, P c, P normale, List<P> points)
        {
            var d = q - p;
            double pente = d.Scalaire(normale), longueur = normale.Norme;
            if (longueur < 1e-12 || Math.Abs(pente) <= 1e-9 * longueur * d.Norme) return; // dans le plan du triangle : ses voisins donneront les coins
            var t = (a - p).Scalaire(normale) / pente;
            if (t < -1e-9 || t > 1 + 1e-9) return;
            var x = p + d * t;
            if (Marge(x, a, b, c, normale, longueur) >= -Contact) points.Add(x);
        }

        static void Interieurs(Maillage de, Maillage dans, P min, P max, List<P> region)
        {
            if (!dans.Ferme) return;
            foreach (var s in de.Sommets)
                if (SeTouchent(s, s, min, max) && Contient(dans, s)) region.Add(s);
        }

        /// <summary>Un point est dans un volume si une demi-droite qui en part traverse un nombre impair de faces.</summary>
        public static bool Contient(Maillage m, P p)
        {
            if (!SeTouchent(p, p, m.Min, m.Max)) return false;
            var dedans = false;
            foreach (var rayon in Rayons)
            {
                dedans = false;
                var douteux = false;
                for (var i = 0; i < m.Normales.Length && !douteux; i++)
                {
                    var n = m.Normales[i];
                    double longueur = n.Norme, pente = rayon.Scalaire(n);
                    if (longueur < 1e-12 || Math.Abs(pente) < 1e-9 * longueur) continue;
                    P a = m.Sommet(i, 0), b = m.Sommet(i, 1), c = m.Sommet(i, 2);
                    var t = (a - p).Scalaire(n) / pente;
                    if (t < -Contact) continue;
                    var marge = Marge(p + rayon * t, a, b, c, n, longueur);
                    if (marge < -1e-9) continue;
                    if (t <= Contact) return true; // sur la surface
                    if (marge < 1e-9) douteux = true; // passe exactement sur une arête : on essaie une autre direction
                    dedans = !dedans;
                }
                if (!douteux) return dedans;
            }
            return dedans;
        }

        static P DansLaMatiere(Maillage a, Maillage b, List<P> region)
        {
            bool Bon(P p) => (!a.Ferme || Contient(a, p)) && (!b.Ferme || Contient(b, p));
            var (min, max) = Maillage.Boite(region);
            var centre = (min + max) * 0.5;
            if (Bon(centre)) return centre;
            var moyenne = region.Aggregate((s, p) => s + p) * (1.0 / region.Count);
            if (Bon(moyenne)) return moyenne;
            // Partie commune en anneau ou en L : on cherche entre ses coins.
            var pas = Math.Max(1, region.Count / 16);
            var coins = region.Where((_, i) => i % pas == 0).ToList();
            var milieux = from i in Enumerable.Range(0, coins.Count) from j in Enumerable.Range(0, i) select (coins[i] + coins[j]) * 0.5;
            foreach (var p in milieux.OrderBy(p => (p - centre).Norme)) if (Bon(p)) return p;
            return region.OrderBy(p => (p - centre).Norme).First();
        }

        // ------------------------------------------------------------------ passage dans une paroi

        /// <summary>Dit si le réseau traverse la paroi, et quelle place il y prend.</summary>
        public static Passage Traverser(Maillage reseau, Maillage paroi, Contact contact)
        {
            var (n, part) = paroi.Principale;
            if (part < 0.5 && contact.NormalesB.Count > 0) // paroi courbe : la direction à l'endroit touché
                n = contact.NormalesB.Aggregate(new P(), (s, v) => s + (v.Scalaire(contact.NormalesB[0]) < 0 ? v * -1 : v)).Unitaire;
            var c = contact.Point;
            var hauteurs = contact.Region.Select(p => (p - c).Scalaire(n)).ToList();
            double r0 = hauteurs.Min(), r1 = hauteurs.Max();
            var epaisseur = Epaisseur(paroi, c, n);
            if (epaisseur == null && part >= 0.5)
            {
                var toutes = paroi.Sommets.Select(p => (p - c).Scalaire(n)).ToList();
                epaisseur = (toutes.Min(), toutes.Max());
            }
            var (f0, f1) = epaisseur ?? (double.MinValue, double.MaxValue);
            var jeu = Jeu(f1 - f0);
            var traverse = r0 <= f0 + jeu && r1 >= f1 - jeu;
            var plan = c + n * (traverse ? (f0 + f1) / 2 : (Math.Max(r0, f0) + Math.Min(r1, f1)) / 2);

            P Aplatir(P p) => p - n * (p - plan).Scalaire(n);
            var region = contact.Region.Select(Aplatir).ToList();
            var coupe = Trancher(reseau, plan, n, region);
            // La partie commune compte aussi : un réseau en biais occupe plus de place que sa section.
            var place = Geometrie.Enveloppe([.. coupe, .. region], n);
            var passage = new Passage { Direction = n, Axe = plan, De = r0 + c.Scalaire(n), A = r1 + c.Scalaire(n), Face1 = f0 + c.Scalaire(n), Face2 = f1 + c.Scalaire(n) };
            if (place.Count > 2)
            {
                var (forme, l, h) = Geometrie.Mesurer(place, n);
                (passage.Forme, passage.LargeurMm, passage.HauteurMm) = (forme, (int)Math.Round(l * 1000), (int)Math.Round(h * 1000));
                passage.Axe = Aplatir(Geometrie.Milieu(place, n));
            }
            var touche = Geometrie.Enveloppe(region, n);
            var plein = place.Count < 3 || touche.Count > 2 && Geometrie.Aire(touche) >= 0.5 * Geometrie.Aire(place);
            passage.Etat = !traverse ? Passage.Non : plein ? Passage.Oui : Passage.EnPartie;
            return passage;
        }

        static double Jeu(double epaisseur) => Math.Max(0.003, 0.05 * Math.Min(epaisseur, 1));

        /// <summary>Faces de la paroi de part et d'autre du point, le long de n. Null si le point n'est pas dedans.</summary>
        static (double, double)? Epaisseur(Maillage paroi, P point, P n)
        {
            var u = (Math.Abs(n.Z) < 0.9 ? new P(0, 0, 1) : new P(1, 0, 0)).Vectoriel(n).Unitaire;
            var v = n.Vectoriel(u);
            // Un point au bord d'un trou donne un résultat incertain : on essaie aussi juste à côté.
            foreach (var (du, dv) in new[] { (0.0, 0.0), (0.0021, 0.0013), (-0.0021, 0.0013), (0.0013, -0.0021), (-0.0013, -0.0021) })
            {
                var p = point + u * du + v * dv;
                var croisements = new List<double>();
                for (var i = 0; i < paroi.Normales.Length; i++)
                {
                    var normale = paroi.Normales[i];
                    double longueur = normale.Norme, pente = n.Scalaire(normale);
                    if (longueur < 1e-12 || Math.Abs(pente) < 1e-6 * longueur) continue;
                    var t = (paroi.Sommet(i, 0) - p).Scalaire(normale) / pente;
                    if (Marge(p + n * t, paroi.Sommet(i, 0), paroi.Sommet(i, 1), paroi.Sommet(i, 2), normale, longueur) >= 0) croisements.Add(t);
                }
                if (croisements.Count == 0 || croisements.Count % 2 != 0) continue;
                croisements.Sort();
                var pleins = new List<(double De, double A)>();
                for (var i = 0; i < croisements.Count; i += 2) // les couches d'un même mur se touchent : une seule épaisseur
                    if (pleins.Count > 0 && croisements[i] - pleins[pleins.Count - 1].A < 0.002) pleins[pleins.Count - 1] = (pleins[pleins.Count - 1].De, croisements[i + 1]);
                    else pleins.Add((croisements[i], croisements[i + 1]));
                foreach (var (de, a) in pleins) if (de <= 0.001 && a >= -0.001) return (de, a);
            }
            return null;
        }

        /// <summary>Contour du réseau dans le plan de la paroi, là où il la touche.</summary>
        static List<P> Trancher(Maillage m, P plan, P n, List<P> region)
        {
            var points = new List<P>();
            var parent = new List<int>();
            var index = new Dictionary<(long, long, long), int>();
            int Racine(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
            int Placer(P p)
            {
                var cle = ((long)Math.Round(p.X * 1e5), (long)Math.Round(p.Y * 1e5), (long)Math.Round(p.Z * 1e5));
                if (index.TryGetValue(cle, out var i)) return i;
                index[cle] = points.Count; parent.Add(points.Count); points.Add(p);
                return points.Count - 1;
            }
            var hauteur = m.Sommets.Select(s => (s - plan).Scalaire(n)).ToArray();
            for (var i = 0; i < m.Triangles.Length; i += 3)
            {
                int premier = -1;
                for (var k = 0; k < 3; k++)
                {
                    int a = m.Triangles[i + k], b = m.Triangles[i + (k + 1) % 3];
                    if (hauteur[a] >= 0 == hauteur[b] >= 0) continue;
                    if (hauteur[a] < 0) (a, b) = (b, a); // toujours dans le même sens : deux triangles voisins donnent le même point
                    var bout = Placer(m.Sommets[a] + (m.Sommets[b] - m.Sommets[a]) * (hauteur[a] / (hauteur[a] - hauteur[b])));
                    if (premier < 0) premier = bout; else parent[Racine(premier)] = Racine(bout);
                }
            }
            var (min, max) = Maillage.Boite(region);
            var marge = new P(0.005, 0.005, 0.005);
            return Enumerable.Range(0, points.Count).GroupBy(Racine).Select(g => g.Select(i => points[i]).ToList())
                .Where(g => { var (bas, haut) = Maillage.Boite(g); return SeTouchent(bas, haut, min - marge, max + marge); })
                .OrderByDescending(g => Geometrie.Enveloppe(g, n) is { Count: > 2 } e ? Geometrie.Aire(e) : 0).FirstOrDefault() ?? [];
        }

        /// <summary>Deux gaines bout à bout dans l'épaisseur d'un mur le traversent à elles deux : il faut bien un trou.</summary>
        public static void Raccorder(IReadOnlyList<Passage> memeParoi)
        {
            foreach (var p in memeParoi.Where(p => p.Etat == Passage.Non).ToList())
            {
                bool EnFace(Passage q)
                {
                    var d = q.Axe - p.Axe;
                    return (d - p.Direction * d.Scalaire(p.Direction)).Norme * 1000 <= Math.Max(p.LargeurMm, p.HauteurMm) / 2.0;
                }
                var chaine = memeParoi.Where(q => Math.Abs(q.Direction.Scalaire(p.Direction)) > 0.99 && EnFace(q)).OrderBy(q => q.De).ToList();
                var fin = p.Face1 + Jeu(p.Face2 - p.Face1);
                foreach (var q in chaine) if (q.De <= fin + 0.02) fin = Math.Max(fin, q.A);
                if (fin >= p.Face2 - Jeu(p.Face2 - p.Face1)) foreach (var q in chaine.Where(q => q.Etat == Passage.Non)) q.Etat = Passage.Oui;
            }
        }
    }
}
