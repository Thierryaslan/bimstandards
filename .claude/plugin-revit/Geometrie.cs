using System;
using System.Collections.Generic;
using System.Linq;

namespace SyntheseTrous
{
    /// <summary>Point ou vecteur, en mètres.</summary>
    public readonly struct P(double x, double y, double z)
    {
        public readonly double X = x, Y = y, Z = z;
        public static P operator -(P a, P b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static P operator +(P a, P b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static P operator *(P a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public double Scalaire(P b) => X * b.X + Y * b.Y + Z * b.Z;
        public P Vectoriel(P b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public double Norme => Math.Sqrt(Scalaire(this));
        public P Unitaire => this * (1 / Norme);
    }

    public sealed class Face
    {
        public P Normale;
        public double Aire;
        public List<List<P>> Contours = [];
    }

    public sealed class Trou
    {
        public string Forme = "";
        public int LargeurMm, HauteurMm;
        public bool Traversant;
        public List<P> Contour = [];
        public P Centre => Geometrie.Centre(Contour);
        public double Bas => Contour.Min(p => p.Z);
        public string Dimensions => Forme == "rond" ? $"Ø{LargeurMm}" : $"{LargeurMm} x {HauteurMm}";
    }

    /// <summary>
    /// Trouve les trous d'une paroi dans sa forme réelle : peu importe qu'ils viennent d'une réservation, d'une ouverture
    /// ou d'un profil modifié. Aucun lien avec Revit ici, pour pouvoir l'essayer sans lui.
    /// </summary>
    public static class Geometrie
    {
        const double MemeDirection = 0.95; // cosinus : accepte une dalle avec une pente

        /// <summary>Milieu de la boîte qui entoure les points.</summary>
        public static P Centre(List<P> c) => new(
            (c.Min(p => p.X) + c.Max(p => p.X)) / 2, (c.Min(p => p.Y) + c.Max(p => p.Y)) / 2, (c.Min(p => p.Z) + c.Max(p => p.Z)) / 2);

        static P Orientation(List<P> c)
        {
            var total = new P();
            for (var i = 0; i < c.Count; i++) total += (c[i] - c[0]).Vectoriel(c[(i + 1) % c.Count] - c[0]);
            return total;
        }

        public static double Aire(List<P> c) => Orientation(c).Norme / 2;
        public static P Normale(List<P> c) => Orientation(c).Unitaire;

        /// <summary>Le point est-il dans le contour, vu dans l'axe de la paroi ?</summary>
        public static bool Dedans(P p, List<P> contour, P normale)
        {
            var u = (Math.Abs(normale.Z) < 0.9 ? new P(0, 0, 1) : new P(1, 0, 0)).Vectoriel(normale).Unitaire;
            var v = normale.Vectoriel(u);
            var dedans = false;
            for (var i = 0; i < contour.Count; i++)
            {
                P a = contour[i] - p, b = contour[(i + 1) % contour.Count] - p;
                double x1 = a.Scalaire(u), y1 = a.Scalaire(v), x2 = b.Scalaire(u), y2 = b.Scalaire(v);
                if (y1 > 0 != y2 > 0 && x1 - y1 * (x2 - x1) / (y2 - y1) > 0) dedans = !dedans;
            }
            return dedans;
        }

        static (P U, P V) Axes(P normale)
        {
            var u = (Math.Abs(normale.Z) < 0.7 ? new P(0, 0, 1) : new P(1, 0, 0)).Vectoriel(normale).Unitaire;
            return (u, normale.Vectoriel(u));
        }

        /// <summary>Milieu du contour, vu dans l'axe de la paroi.</summary>
        public static P Milieu(List<P> c, P normale)
        {
            var (u, v) = Axes(normale);
            double M(P axe) => (c.Min(p => p.Scalaire(axe)) + c.Max(p => p.Scalaire(axe))) / 2;
            return u * M(u) + v * M(v) + normale * c[0].Scalaire(normale);
        }

        /// <summary>Le contour tendu autour des points, vu dans l'axe de la paroi. Les points à moins de 0,2 mm d'un côté sont oubliés.</summary>
        public static List<P> Enveloppe(List<P> points, P normale)
        {
            var (u, v) = Axes(normale);
            var tries = points.Select(p => (P: p, X: p.Scalaire(u), Y: p.Scalaire(v))).OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
            List<(P P, double X, double Y)> Moitie(IEnumerable<(P P, double X, double Y)> suite)
            {
                var h = new List<(P P, double X, double Y)>();
                foreach (var p in suite)
                {
                    if (h.Count > 0 && Math.Abs(h[h.Count - 1].X - p.X) + Math.Abs(h[h.Count - 1].Y - p.Y) < 1e-6) continue;
                    while (h.Count > 1)
                    {
                        var (a, b) = (h[h.Count - 2], h[h.Count - 1]);
                        if ((b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X) > 0) break;
                        h.RemoveAt(h.Count - 1);
                    }
                    h.Add(p);
                }
                return h;
            }
            List<(P P, double X, double Y)> bas = Moitie(tries), haut = Moitie(Enumerable.Reverse(tries));
            var tour = bas.Take(Math.Max(1, bas.Count - 1)).Concat(haut.Take(Math.Max(0, haut.Count - 1))).ToList();
            for (var i = 0; i < tour.Count && tour.Count > 3;)
            {
                var (a, b, c) = (tour[(i + tour.Count - 1) % tour.Count], tour[i], tour[(i + 1) % tour.Count]);
                double dx = c.X - a.X, dy = c.Y - a.Y, l = Math.Sqrt(dx * dx + dy * dy);
                if (l < 1e-9 || Math.Abs(dx * (b.Y - a.Y) - dy * (b.X - a.X)) / l < 0.0002) tour.RemoveAt(i); else i++;
            }
            return tour.Select(p => p.P).ToList();
        }

        static double Etendue(List<P> c, P axe) => c.Max(p => p.Scalaire(axe)) - c.Min(p => p.Scalaire(axe));

        /// <summary>Dans un mur, la hauteur est verticale. Dans une dalle, la largeur est le grand côté.</summary>
        public static (string Forme, double Largeur, double Hauteur) Mesurer(List<P> contour, P normale)
        {
            var centre = Centre(contour);
            var rayons = contour.Select(p => (p - centre).Norme).ToList();
            double grand = rayons.Max(), largeur, hauteur;
            if (contour.Count >= 6 && grand - rayons.Min() <= 0.02 * grand + 0.001) return ("rond", 2 * grand, 2 * grand);
            if (Math.Abs(normale.Z) < 0.7)
            {
                var u = new P(0, 0, 1).Vectoriel(normale).Unitaire;
                (largeur, hauteur) = (Etendue(contour, u), Etendue(contour, normale.Vectoriel(u)));
            }
            else
            {
                var u = contour.Select((p, i) => contour[(i + 1) % contour.Count] - p).OrderByDescending(v => v.Norme).First().Unitaire;
                double a = Etendue(contour, u), b = Etendue(contour, normale.Vectoriel(u));
                (largeur, hauteur) = (Math.Max(a, b), Math.Min(a, b));
            }
            return (Aire(contour) >= 0.98 * largeur * hauteur ? "rectangulaire" : "autre", largeur, hauteur);
        }

        /// <summary>Un trou est un contour intérieur d'une des deux grandes faces. S'il est sur les deux, il traverse.</summary>
        public static (List<List<P>> Bords, List<Trou> Trous) Decrire(List<Face> faces)
        {
            var groupes = new List<List<Face>>();
            foreach (var f in faces)
            {
                var g = groupes.Find(x => Math.Abs(x[0].Normale.Scalaire(f.Normale)) > MemeDirection);
                if (g == null) groupes.Add([f]); else g.Add(f);
            }
            var grandes = groupes.OrderByDescending(g => g.Sum(f => f.Aire)).First();
            var direction = grandes[0].Normale;

            List<List<P>> bords = [], bordsDos = [], devant = [], dos = [];
            foreach (var f in grandes)
            {
                var contours = f.Contours.Where(c => c.Count > 2).OrderByDescending(Aire).ToList();
                if (contours.Count == 0) continue;
                var cote = f.Normale.Scalaire(direction) > 0;
                (cote ? bords : bordsDos).Add(contours[0]);
                (cote ? devant : dos).AddRange(contours.Skip(1).Where(c => Aire(c) > 1e-5));
            }

            double Ecart(List<P> a, List<P> b) // vu dans l'axe de la paroi
            {
                var d = Centre(a) - Centre(b);
                return (d - direction * d.Scalaire(direction)).Norme;
            }
            Trou Creer(List<P> contour, bool traversant)
            {
                var (forme, l, h) = Mesurer(contour, direction);
                return new Trou { Forme = forme, LargeurMm = (int)Math.Round(l * 1000), HauteurMm = (int)Math.Round(h * 1000),
                                  Traversant = traversant, Contour = contour };
            }
            var trous = new List<Trou>();
            foreach (var contour in devant)
            {
                var (_, l, h) = Mesurer(contour, direction);
                var proche = dos.OrderBy(autre => Ecart(contour, autre)).FirstOrDefault();
                var traverse = proche != null && Ecart(contour, proche) <= Math.Max(0.05, Math.Min(l, h) / 4);
                if (traverse) dos.Remove(proche!);
                // Des deux côtés, le plus petit : c'est la section qui passe vraiment. À égalité, toujours le même côté.
                trous.Add(Creer(traverse && Aire(proche!) < 0.99 * Aire(contour) ? proche! : contour, traverse));
            }
            trous.AddRange(dos.Select(c => Creer(c, false)));
            return (bords.Count > 0 ? bords : bordsDos,
                    trous.OrderBy(t => t.Centre.X).ThenBy(t => t.Centre.Y).ThenBy(t => t.Centre.Z).ToList());
        }
    }
}
