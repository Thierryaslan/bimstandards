using System;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SyntheseTrous
{
    /// <summary>Le bouton « Afficher les clashs ». Ajoute des repères et une vue 3D. Ne modifie aucun réseau.</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class AfficherClashs : IExternalCommand
    {
        const string Titre = "Afficher les clashs";

        public Result Execute(ExternalCommandData donnees, ref string message, ElementSet elements)
        {
            var ui = donnees.Application.ActiveUIDocument;
            var doc = ui?.Document;
            Result Refuser(string texte) { TaskDialog.Show(Titre, texte); return Result.Cancelled; }
            if (doc == null || doc.IsFamilyDocument) return Refuser("Ouvre d'abord la maquette de synthèse, celle où tu modifies les réseaux.");

            var dialogue = new Microsoft.Win32.OpenFileDialog { Title = "Quel suivi afficher ?", Filter = "Suivi des clashs (*.xlsx)|*.xlsx" };
            if (dialogue.ShowDialog() != true) return Result.Cancelled;
            try
            {
                var sujets = Suivi.Lire(dialogue.FileName).Where(s => s.Tri != Sujet.Ignorer).ToList();
                var lotsAPart = sujets.Where(s => s.APart != "").GroupBy(s => s.APart).ToList();
                if (lotsAPart.Count > 0 && new TaskDialog(Titre)
                    {
                        MainInstruction = $"Afficher aussi les sujets mis à part ({string.Join(", ", lotsAPart.Select(g => $"{g.Key} : {g.Count()}"))}) ?",
                        MainContent = "Ils ont leur propre onglet dans le suivi, parce qu'ils sont nombreux.",
                        CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No, DefaultButton = TaskDialogResult.No,
                    }.Show() != TaskDialogResult.Yes)
                    sujets.RemoveAll(s => s.APart != "");

                var endroits = sujets.SelectMany(s => s.Endroits).ToList();
                if (endroits.Count == 0) return Refuser("Ce suivi ne contient aucun clash à traiter dont la position est connue.");
                var place = new Localisation(Detection.Maquettes(doc).Chargees);
                var (juste, retrouves, verifiables) = place.Caler(endroits);
                if (!juste)
                    return Refuser((verifiables == 0 ? "Aucun objet du suivi n'existe dans cette maquette ni dans ses liens chargés."
                                                     : $"Les positions du suivi ne tombent pas sur les objets de cette maquette ({retrouves} sur {verifiables}).")
                                   + "\n\nRien n'a été posé. Vérifie que c'est la bonne maquette et que ses liens sont chargés. Si les réseaux ont été recopiés depuis, "
                                   + "relance « Détecter les clashs » ici et refais le tri avec Claude.");

                var vue = Marques.Poser(doc, endroits);
                ui!.ActiveView = vue;
                var sansPlace = sujets.Count(s => s.Endroits.Count == 0);
                FenetreListe.Ouvrir(donnees.Application, doc, place, endroits, $"{endroits.Count} repères posés pour {sujets.Count - sansPlace} sujets."
                    + (sansPlace == 0 ? "" : $" {sansPlace} sujet(s) sans position, non affiché(s).")
                    + (retrouves == verifiables ? "" : $" {verifiables - retrouves} clash(s) ne touchent plus leurs objets : réseaux déjà déplacés, ou suivi ancien.")
                    + " Clique sur une ligne pour y aller.");
                return Result.Succeeded;
            }
            catch (InvalidDataException e) { return Refuser(e.Message); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Refuser("Lecture impossible.\n\n" + e.Message); }
            catch (Exception e)
            {
                new TaskDialog(Titre) { MainInstruction = "L'affichage s'est arrêté sur une erreur", ExpandedContent = e.ToString(),
                                        MainContent = "Aucun réseau n'a été modifié. Envoie une capture de cette fenêtre, détails ouverts.\n\n" + e.Message }.Show();
                return Result.Failed;
            }
        }
    }

    /// <summary>Le bouton « Retirer les repères », avant de diffuser la maquette.</summary>
    [Transaction(TransactionMode.Manual)]
    public sealed class RetirerReperes : IExternalCommand
    {
        const string Titre = "Retirer les repères";

        public Result Execute(ExternalCommandData donnees, ref string message, ElementSet elements)
        {
            var ui = donnees.Application.ActiveUIDocument;
            if (ui?.Document is not { IsFamilyDocument: false } doc) return Result.Cancelled;
            var nombre = Marques.Compter(doc);
            if (nombre == 0 && Marques.Vue(doc) == null)
            {
                TaskDialog.Show(Titre, "Il n'y a aucun repère de clash dans cette maquette.");
                return Result.Cancelled;
            }
            if (new TaskDialog(Titre)
                {
                    MainInstruction = $"Retirer les {nombre} repères de clash ?",
                    MainContent = $"La vue 3D « {Marques.NomVue} » est supprimée aussi. Les réseaux ne changent pas.",
                    CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No, DefaultButton = TaskDialogResult.Yes,
                }.Show() != TaskDialogResult.Yes) return Result.Cancelled;
            try
            {
                FenetreListe.Fermer();
                if (!Marques.Retirer(ui))
                    TaskDialog.Show(Titre, $"Les repères sont retirés. La vue « {Marques.NomVue} » reste, car c'est la seule ouverte : ouvre une autre vue et relance pour la supprimer.");
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException e)
            {
                TaskDialog.Show(Titre, "Revit a refusé. Si la maquette est partagée, un collègue a peut-être la main sur un repère : synchronisez, puis relance.\n\n" + e.Message);
                return Result.Failed;
            }
        }
    }
}
