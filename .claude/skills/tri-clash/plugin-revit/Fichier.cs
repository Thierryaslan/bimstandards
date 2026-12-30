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

        public static string HauteurSurNiveau(Paroi paroi, Trou t) =>
            paroi.AltitudeNiveau is { } z ? Nombre(t.Bas - z, "0.00") : "";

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
        static string Contour(List<P> c) => Liste(c.Select(p => Point(new P(Math.Round(p.X, 4), Math.Round(p.Y, 4), Math.Round(p.Z, 4)))));

        static string Fiche(Paroi p)
        {
            var debut = $"{Texte(p.Id.ToString(Neutre))}:{{\"categorie\":{Texte(p.Categorie)},\"type\":{Texte(p.Type)},\"niveau\":{Texte(p.Niveau)}";
            if (p.NonLu != null) return debut + $",\"non_lu\":{Texte(p.NonLu)}}}";
            var trous = p.Trous.Select(t => $"{{\"forme\":{Texte(t.Forme)},\"largeur_mm\":{t.LargeurMm},\"hauteur_mm\":{t.HauteurMm}," +
                                            $"\"traversant\":{(t.Traversant ? "true" : "false")},\"contour\":{Contour(t.Contour)}}}");
            return debut + $",\"bords\":{Liste(p.Bords.Select(Contour))},\"trous\":{Liste(trous)}}}";
        }

        /// <summary>Renvoie le chemin du .csv.</summary>
        public static string Ecrire(string chemin, string maquette, string revit, Dictionary<string, Repere> reperes, List<Paroi> parois)
        {
            var json = new StringBuilder($"{{\"format\":\"trous-revit\",\"version\":1,\"maquette\":{Texte(maquette)},\"revit\":{Texte(revit)},")
                .Append($"\"date\":\"{DateTime.Today.ToString("yyyy-MM-dd", Neutre)}\",\"reperes\":{{")
                .Append(string.Join(",", reperes.Select(r => $"{Texte(r.Key)}:[{Point(r.Value.Origine)},{Point(r.Value.X)},{Point(r.Value.Y)}]")))
                .Append("},\"parois\":{\n").Append(string.Join(",\n", parois.Select(Fiche))).Append("\n}}");
            File.WriteAllText(chemin, json.ToString(), new UTF8Encoding(false));

            var csv = new StringBuilder("ID paroi;Catégorie;Type;Niveau;Forme;Largeur (mm);Hauteur (mm);Traversant;" +
                                        "Bas du trou / niveau (m);X centre (m);Y centre (m);Z centre (m)\r\n");
            foreach (var p in parois)
                foreach (var t in p.Trous)
                {
                    var c = reperes["partage"].Placer(t.Centre);
                    csv.Append(string.Join(";", new[]
                    {
                        p.Id.ToString(Neutre), p.Categorie, p.Type, p.Niveau, t.Forme, t.LargeurMm.ToString(Neutre),
                        t.HauteurMm.ToString(Neutre), t.Traversant ? "oui" : "vu d'un seul côté", HauteurSurNiveau(p, t),
                        Nombre(c.X, "0.000"), Nombre(c.Y, "0.000"), Nombre(c.Z, "0.000"),
                    }.Select(v => v.Replace(';', ',')))).Append("\r\n");
                }
            var tableau = Path.ChangeExtension(chemin, ".csv");
            File.WriteAllText(tableau, csv.ToString(), new UTF8Encoding(true)); // avec la marque qui fait lire les accents à Excel
            return tableau;
        }

        /// <summary>Texte affiché pour les parois sélectionnées.</summary>
        public static string Resume(List<Paroi> parois)
        {
            var b = new StringBuilder();
            foreach (var p in parois)
            {
                b.AppendLine($"{p.Type} (ID {p.Id})");
                if (p.NonLu != null) b.AppendLine($"  Non contrôlé : {p.NonLu}");
                else if (p.Trous.Count == 0) b.AppendLine("  Aucun trou à l'intérieur de cette paroi");
                foreach (var t in p.Trous)
                {
                    var h = HauteurSurNiveau(p, t);
                    b.AppendLine($"  {t.Forme} {t.Dimensions} mm" + (h == "" ? "" : $", bas à {h} m du niveau {p.Niveau}")
                                 + (t.Traversant ? "" : ", vu d'un seul côté"));
                }
            }
            return b.ToString();
        }
    }
}
