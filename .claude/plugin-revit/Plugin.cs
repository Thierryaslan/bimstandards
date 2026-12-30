using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SyntheseTrous
{
    /// <summary>Ajoute les boutons dans l'onglet indiqué par onglet.txt.</summary>
    public sealed class Plugin : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication app)
        {
            // Quand tous les plugins sont chargés : créer avant lui l'onglet d'un autre plugin pourrait l'empêcher de démarrer.
            app.ControlledApplication.ApplicationInitialized += (source, _) =>
            {
                if (source is Autodesk.Revit.ApplicationServices.Application revit) AjouterBoutons(new UIApplication(revit));
            };
            return Result.Succeeded;
        }

        static void AjouterBoutons(UIApplication ui)
        {
            var dossier = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? "";
            var onglet = Ruban.LireOnglet(Path.Combine(dossier, "onglet.txt"));
            void Ajouter(string panneau, Type commande, string texte, string image, string aide, string suite)
            {
                var bouton = new PushButtonData("SyntheseTrous." + commande.Name, texte, typeof(Plugin).Assembly.Location, commande.FullName) { ToolTip = aide, LongDescription = suite };
                using (var flux = typeof(Plugin).Assembly.GetManifestResourceStream(image))
                    if (flux != null) bouton.LargeImage = BitmapFrame.Create(flux, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                Ruban.Panneau(ui, onglet, panneau).AddItem(bouton);
            }
            Ajouter("Clashs", typeof(DetecterClashs), "Détecter\nles clashs", "icone-clashs.png",
                    "Cherche les conflits entre les maquettes en lien, sans passer par Navisworks. Ne modifie rien.",
                    "À lancer dans la maquette de synthèse. Crée un fichier à donner à Claude, avec les trous et les réservations de la structure.");
            Ajouter("Clashs", typeof(AfficherClashs), "Afficher\nles clashs", "icone-afficher.png",
                    "Pose un repère à l'endroit de chaque clash du suivi Excel, et ouvre la liste pour passer de l'un à l'autre.",
                    "À lancer dans la maquette où tu modifies les réseaux. Ajoute seulement les repères et une vue 3D. Ne modifie aucun réseau.");
            Ajouter("Clashs", typeof(RetirerReperes), "Retirer\nles repères", "icone-retirer.png",
                    "Retire tous les repères de clash et leur vue 3D. À faire avant de diffuser la maquette.", "Les réseaux ne changent pas.");
            Ajouter("Réservations", typeof(ListerTrous), "Lister\nles trous", "icone.png",
                    "Liste les trous des murs, dalles, radiers et toits de la maquette ouverte, et les réservations posées mais pas percées. Ne modifie rien.",
                    "Avec un mur ou une dalle déjà sélectionné, affiche seulement ses trous, sans créer de fichier.");
        }

        public Result OnShutdown(UIControlledApplication app) => Result.Succeeded;
    }

    /// <summary>Le bouton « Lister les trous ». ReadOnly : Revit refuse toute modification de la maquette pendant cette commande.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class ListerTrous : IExternalCommand
    {
        const string Titre = "Lister les trous";

        public Result Execute(ExternalCommandData donnees, ref string message, ElementSet elements)
        {
            var fenetre = donnees.Application.ActiveUIDocument;
            var doc = fenetre?.Document;
            if (doc == null || doc.IsFamilyDocument)
            {
                TaskDialog.Show(Titre, "Ouvre d'abord la maquette structure.");
                return Result.Cancelled;
            }
            var options = new Options { DetailLevel = ViewDetailLevel.Fine };

            var selection = fenetre!.Selection.GetElementIds();
            var choisies = selection.Count == 0 ? [] : Lecture.Chercher(doc, selection);
            if (selection.Count > 0 && choisies.Count == 0)
            {
                TaskDialog.Show(Titre, "La sélection ne contient ni mur ni dalle. Sélectionne une paroi pour voir ses trous, " +
                                       "ou ne sélectionne rien pour créer la liste de toute la maquette.");
                return Result.Cancelled;
            }
            if (choisies.Count > 0)
            {
                var lues = choisies.Select(e => Lecture.Lire(doc, e, options)).OfType<Paroi>().ToList();
                var posees = Reservations.Lire(doc, options);
                Reservations.Situer(posees, lues);
                new TaskDialog(Titre)
                {
                    MainInstruction = $"{lues.Sum(p => p.Trous.Count)} trou(s) et {posees.Count(r => r.Percee == false)} réservation(s) pas percée(s) dans la sélection",
                    MainContent = lues.Count == 0 ? "Cet élément n'a pas de volume (mur-rideau ou mur empilé)." : Fichier.Resume(lues, posees),
                    FooterText = "Les ouvertures qui touchent le bord (porte, passage en tête de voile) ne sont pas comptées. " +
                                 "Pour créer le fichier de toute la maquette, ne sélectionne rien.",
                }.Show();
                return Result.Succeeded;
            }

            var parois = Lecture.Chercher(doc);
            if (parois.Count == 0)
            {
                TaskDialog.Show(Titre, "Aucun mur ni dalle dans cette maquette. Si la structure est un lien, ouvre directement son fichier.");
                return Result.Cancelled;
            }
            var maquette = Regex.Replace(doc.Title, @"\.rvt$", "", RegexOptions.IgnoreCase);
            var dialogue = new Microsoft.Win32.SaveFileDialog
            {
                Title = $"Où enregistrer la liste des trous ? ({parois.Count} parois à lire)",
                Filter = "Liste des trous (*.json)|*.json",
                FileName = $"trous-{string.Join("_", maquette.Split(Path.GetInvalidFileNameChars()))}.json",
            };
            if (dialogue.ShowDialog() != true) return Result.Cancelled;

            var fiches = parois.Select(e => Lecture.Lire(doc, e, options)).OfType<Paroi>().ToList();
            var reservations = Reservations.Lire(doc, options);
            Reservations.Situer(reservations, fiches);
            string tableau;
            try
            {
                tableau = Fichier.Ecrire(dialogue.FileName, maquette, doc.Application.VersionNumber, Lecture.Reperes(doc), fiches, reservations);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                TaskDialog.Show(Titre, "Écriture impossible. Si le fichier .csv est ouvert dans Excel, ferme-le, puis relance.\n\n" + e.Message);
                return Result.Failed;
            }

            var nonLues = fiches.Where(p => p.NonLu != null).ToList();
            var fin = new TaskDialog(Titre)
            {
                MainInstruction = $"{fiches.Sum(p => p.Trous.Count)} trous trouvés dans {fiches.Count} parois",
                MainContent = $"{reservations.Count} réservations posées, dont {reservations.Count(r => r.Percee == false)} pas percées.\n\nÀ donner à Claude avec le rapport de clash :\n{dialogue.FileName}\n\nMême liste, pour Excel :\n{tableau}" +
                              (nonLues.Count == 0 ? "" : $"\n\n{nonLues.Count} paroi(s) non contrôlée(s), notées dans le fichier."),
                ExpandedContent = string.Join("\n", nonLues.Take(30).Select(p => $"{p.Id} ({p.Type}) : {p.NonLu}")),
                CommonButtons = TaskDialogCommonButtons.Close,
            };
            fin.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Ouvrir le dossier");
            if (fin.Show() == TaskDialogResult.CommandLink1)
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{dialogue.FileName}\"") { UseShellExecute = true });
            return Result.Succeeded;
        }
    }
}
