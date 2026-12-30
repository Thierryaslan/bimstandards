using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace SyntheseTrous
{
    /// <summary>Écrit la liste : un .json pour tri-clash, un .csv pour Excel.</summary>
    public static class Fichier
    {
        static readonly CultureInfo Neutre = CultureInfo.InvariantCulture;

        /// <summary>Les nombres en français : virgule décimale, même si Windows est réglé autrement.</summary>
        public static string Nombre(double v, string format) => v.ToString(format, Neutre).Replace('.', ',');

        static string Hauteur(double bas, double? niveau) => niveau is { } z ? Nombre(bas - z, "0.00") : "";
        static string CasesEnClair(Reservation r) => r.Cases.Count == 0 ? "aucune case cochée" : string.Join(", ", r.Cases);

        static string Texte(string? s)
        {
            if (s == null) return "null";
            var b = new StringBuilder("\"");
            foreach (var c in s)
                b.Append(c is '"' or '\\' ? "\\" + c : c < ' ' ? "\\u" + ((int)c).ToString("x4") : c.ToString());
            return b.Append('"').ToString();
        }

        static string Valeur(double v) => Math.Round(v, 9).ToString("0.#########", Neutre);
        static string Liste(IEnumerable<string> valeurs) => "[" + string.Join(",", valeurs) + "]";
        static string Point(P p) => Liste(new[] { p.X, p.Y, p.Z }.Select(Valeur));
        static string PointArrondi(P p) => Point(new P(Math.Round(p.X, 4), Math.Round(p.Y, 4), Math.Round(p.Z, 4)));
        static string Contour(IEnumerable<P> c) => Liste(c.Select(PointArrondi));

        static string Fiche(Paroi p)
        {
            var debut = $"{Texte(p.Id.ToString(Neutre))}:{{\"categorie\":{Texte(p.Categorie)},\"type\":{Texte(p.Type)},\"niveau\":{Texte(p.Niveau)}";
            if (p.NonLu != null) return debut + $",\"non_lu\":{Texte(p.NonLu)}}}";
            var trous = p.Trous.Select(t => $"{{\"forme\":{Texte(t.Forme)},\"largeur_mm\":{t.LargeurMm},\"hauteur_mm\":{t.HauteurMm}," +
                                            $"\"traversant\":{(t.Traversant ? "true" : "false")},\"contour\":{Contour(t.Contour)}}}");
            return debut + $",\"bords\":{Liste(p.Bords.Select(Contour))},\"trous\":{Liste(trous)}}}";
        }

        static string Fiche(Reservation r) =>
            $"{{\"id\":{Texte(r.Id.ToString(Neutre))},\"famille\":{Texte(r.Famille)},\"type\":{Texte(r.Type)},\"niveau\":{Texte(r.Niveau)}," +
            $"\"forme\":{Texte(r.Forme)},\"largeur_mm\":{r.Section.Largeur},\"hauteur_mm\":{r.Section.Hauteur},\"centre\":{PointArrondi(r.Centre)}," +
            $"\"axes\":{Contour(r.Axes)},\"cases\":{Liste(r.Cases.Select(Texte))}," +
            $"\"percee\":{(r.Percee is { } p ? p ? "true" : "false" : "null")},\"paroi\":{Texte(r.Paroi?.ToString(Neutre))}}}";

        /// <summary>La liste des trous et des réservations, telle que la lit tri-clash.</summary>
        public static string Json(string maquette, string revit, Dictionary<string, Repere> reperes, List<Paroi> parois, List<Reservation> reservations) =>
            new StringBuilder($"{{\"format\":\"trous-revit\",\"version\":1,\"maquette\":{Texte(maquette)},\"revit\":{Texte(revit)},")
                .Append($"\"date\":\"{DateTime.Today.ToString("yyyy-MM-dd", Neutre)}\",\"reperes\":{{")
                .Append(string.Join(",", reperes.Select(r => $"{Texte(r.Key)}:[{Point(r.Value.Origine)},{Point(r.Value.X)},{Point(r.Value.Y)}]")))
                .Append("},\"parois\":{\n").Append(string.Join(",\n", parois.Select(Fiche)))
                .Append("\n},\"reservations\":[\n").Append(string.Join(",\n", reservations.Select(Fiche))).Append("\n]}").ToString();

        /// <summary>Renvoie le chemin du .csv.</summary>
        public static string Ecrire(string chemin, string maquette, string revit, Dictionary<string, Repere> reperes, List<Paroi> parois,
                                    List<Reservation> reservations)
        {
            File.WriteAllText(chemin, Json(maquette, revit, reperes, parois, reservations), new UTF8Encoding(false));

            var csv = new StringBuilder("Nature;ID;Catégorie;Type;Niveau;Forme;Largeur (mm);Hauteur (mm);Détail;" +
                                        "Bas / niveau (m);X centre (m);Y centre (m);Z centre (m)\r\n");
            void Ligne(P centre, params string[] debut)
            {
                var c = reperes["partage"].Placer(centre);
                csv.Append(string.Join(";", debut.Concat(new[] { c.X, c.Y, c.Z }.Select(v => Nombre(v, "0.000")))
                                                 .Select(v => v.Replace(';', ',')))).Append("\r\n");
            }
            foreach (var p in parois)
                foreach (var t in p.Trous)
                    Ligne(t.Centre, "trou", p.Id.ToString(Neutre), p.Categorie, p.Type, p.Niveau, t.Forme, t.LargeurMm.ToString(Neutre),
                          t.HauteurMm.ToString(Neutre), t.Traversant ? "traverse" : "vu d'un seul côté", Hauteur(t.Bas, p.AltitudeNiveau));
            foreach (var r in reservations)
                Ligne(r.Centre, r.Situation, r.Id.ToString(Neutre), r.Famille, r.Type, r.Niveau, r.Forme, r.Section.Largeur.ToString(Neutre),
                      r.Section.Hauteur.ToString(Neutre), (r.Paroi is { } i ? $"paroi {i}, " : "") + CasesEnClair(r), Hauteur(r.Bas, r.AltitudeNiveau));
            var tableau = Path.ChangeExtension(chemin, ".csv");
            File.WriteAllText(tableau, csv.ToString(), new UTF8Encoding(true)); // avec la marque qui fait lire les accents à Excel
            return tableau;
        }

        /// <summary>Texte affiché pour les parois sélectionnées.</summary>
        public static string Resume(List<Paroi> parois, List<Reservation> reservations)
        {
            var b = new StringBuilder();
            string Bas(double z, double? niveau, string nom) => niveau == null ? "" : $", bas à {Hauteur(z, niveau)} m du niveau {nom}";
            foreach (var p in parois)
            {
                b.AppendLine($"{p.Type} (ID {p.Id})");
                if (p.NonLu != null) b.AppendLine($"  Non contrôlé : {p.NonLu}");
                else if (p.Trous.Count == 0) b.AppendLine("  Aucun trou à l'intérieur de cette paroi");
                foreach (var t in p.Trous)
                    b.AppendLine($"  {t.Forme} {t.Dimensions} mm{Bas(t.Bas, p.AltitudeNiveau, p.Niveau)}{(t.Traversant ? "" : ", vu d'un seul côté")}");
                foreach (var r in reservations.Where(r => r.Paroi == p.Id && r.Percee == false))
                    b.AppendLine($"  Réservation posée, PAS PERCÉE : {r.Forme} {r.Dimensions} mm{Bas(r.Bas, r.AltitudeNiveau, r.Niveau)} " +
                                 $"(ID {r.Id}, {CasesEnClair(r)})");
            }
            return b.ToString();
        }
    }
}
