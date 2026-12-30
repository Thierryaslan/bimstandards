using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.UI;

namespace SyntheseTrous
{
    /// <summary>Choisit où mettre le bouton.</summary>
    public static class Ruban
    {
        public const string OngletParDefaut = "Synthèse";

        /// <summary>Première ligne utile de onglet.txt. Les lignes qui commencent par # sont des explications.</summary>
        public static string LireOnglet(string chemin)
        {
            if (!File.Exists(chemin)) return OngletParDefaut;
            var octets = File.ReadAllBytes(chemin);
            string texte;
            try { texte = new UTF8Encoding(false, true).GetString(octets); }
            catch (DecoderFallbackException) { texte = Encoding.GetEncoding(28591).GetString(octets); } // ancien Bloc-notes : accents en ANSI
            return texte.TrimStart('\uFEFF').Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l != "" && l[0] != '#') ?? OngletParDefaut;
        }

        /// <summary>Le panneau de cet onglet, créé s'il manque. Un onglet qui existe déjà est complété, pas remplacé.</summary>
        public static RibbonPanel Panneau(UIApplication ui, string onglet, string nom)
        {
            try { ui.CreateRibbonTab(onglet); }
            catch (Autodesk.Revit.Exceptions.ArgumentException) { } // il existe déjà
            try { return ui.GetRibbonPanels(onglet).FirstOrDefault(p => p.Name == nom) ?? ui.CreateRibbonPanel(onglet, nom); }
            catch (Autodesk.Revit.Exceptions.ApplicationException) // un onglet de Revit lui-même : on se met dans Compléments
            {
                return ui.GetRibbonPanels().FirstOrDefault(p => p.Name == nom) ?? ui.CreateRibbonPanel(nom);
            }
        }
    }
}
