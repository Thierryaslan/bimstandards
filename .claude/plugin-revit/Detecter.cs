using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SyntheseTrous
{
    /// <summary>Le bouton « Détecter les clashs ». ReadOnly : Revit refuse toute modification de la maquette pendant cette commande.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class DetecterClashs : IExternalCommand
    {
        const string Titre = "Détecter les clashs";
        const double Tolerance = 0.001;

        public Result Execute(ExternalCommandData donnees, ref string message, ElementSet elements)
        {
            var ui = donnees.Application;
            var doc = ui.ActiveUIDocument?.Document;
            if (doc == null || doc.IsFamilyDocument)
            {
                TaskDialog.Show(Titre, "Ouvre d'abord la maquette de synthèse, celle où les lots sont en lien.");
                return Result.Cancelled;
            }
            var (maquettes, dechargees) = Detection.Maquettes(doc);
            var modes = Decoupage.Modes(maquettes[0]);
            if (maquettes.Count < 2 && modes.Count < 2)
            {
                TaskDialog.Show(Titre, dechargees.Count > 0 ? "Aucun lien chargé. Recharge-les avec Gérer > Gérer les liens, puis relance."
                                                            : "Cette maquette n'a ni lien Revit, ni réseaux copiés à séparer. Ouvre la maquette de synthèse.");
                return Result.Cancelled;
            }
            var niveaux = Detection.Niveaux(maquettes);
            if (niveaux.Count < 2)
            {
                TaskDialog.Show(Titre, "Il faut au moins deux niveaux, dans cette maquette ou dans un lien.");
                return Result.Cancelled;
            }

            var vue = doc.ActiveView;
            var coupe = vue is View3D { IsSectionBoxActive: true } v ? v.GetSectionBox() : null;
            var choix = new FenetreChoix(maquettes.Skip(1).ToList(), modes, dechargees, niveaux, vue?.GenLevel?.Name, coupe != null, ui.MainWindowHandle);
            if (choix.ShowDialog() != true) return Result.Cancelled;

            var nom = string.Join("_", $"clashs-{choix.Bas.Nom}-{DateTime.Now:yyyy-MM-dd-HHmm}".Split(Path.GetInvalidFileNameChars()));
            var dialogue = new Microsoft.Win32.SaveFileDialog { Title = "Où enregistrer les clashs ?", Filter = "Rapport de clash (*.xml)|*.xml", FileName = nom + ".xml" };
            if (dialogue.ShowDialog() != true) return Result.Cancelled;

            var zone = Detection.Etage(choix.Bas.Altitude, choix.Haut.Altitude);
            if (choix.Coupe && coupe != null)
            {
                var (t, a, b) = (coupe.Transform, coupe.Min, coupe.Max);
                P Demi(XYZ axe, double longueur) => Lecture.EnMetres(axe) * (longueur / 2);
                zone = new Zone(zone.Bas, zone.Haut, Lecture.EnMetres(t.OfPoint((a + b) / 2)), [Demi(t.BasisX, b.X - a.X), Demi(t.BasisY, b.Y - a.Y), Demi(t.BasisZ, b.Z - a.Z)]);
            }

            var chrono = Stopwatch.StartNew();
            Resultat resultat;
            try
            {
                var partage = Lecture.Reperes(doc)["partage"];
                using var progression = new Progression(Titre);
                resultat = Detection.Lancer(maquettes, choix.Reseaux, choix.EnFace, zone, Tolerance, partage, progression.Avancer);
                progression.Avancer("Écriture du fichier", 0, 1);
                Rapport.Ecrire(dialogue.FileName, doc.Title, resultat, zone, Tolerance, partage);
            }
            catch (OperationCanceledException)
            {
                TaskDialog.Show(Titre, "Arrêté. Aucun fichier n'a été créé.");
                return Result.Cancelled;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                TaskDialog.Show(Titre, "Écriture impossible. Si le fichier est ouvert ailleurs, ferme-le, puis relance.\n\n" + e.Message);
                return Result.Failed;
            }
            catch (Exception e)
            {
                new TaskDialog(Titre) { MainInstruction = "Le calcul s'est arrêté sur une erreur", MainContent = "La maquette n'a pas été modifiée. Envoie une capture de cette fenêtre, détails ouverts.\n\n" + e.Message,
                                        ExpandedContent = e.ToString() }.Show();
                return Result.Failed;
            }

            var duree = chrono.Elapsed;
            var vides = resultat.Tests.SelectMany(t => new[] { t.A, t.B }).Distinct().Where(m => m.Objets.Count == 0).Select(m => m.Libelle).ToList();
            var total = resultat.Tests.Sum(t => t.Conflits.Count);
            // Un seul objet derrière beaucoup de clashs : souvent un volume qui n'est pas de la matière. Les murs et les dalles, eux, touchent tout le monde.
            var suspect = resultat.Tests.SelectMany(t => t.Conflits).SelectMany(c => new[] { c.A, c.B }).Where(o => !Detection.EstEpais(o.Categorie))
                                  .GroupBy(o => o).OrderByDescending(g => g.Count()).FirstOrDefault(g => g.Count() >= 30 && g.Count() * 10 >= total);
            var fin = new TaskDialog(Titre)
            {
                MainInstruction = $"{total} clashs trouvés en {(int)duree.TotalMinutes} min {duree.Seconds:00} s",
                MainContent = string.Join("\n", resultat.Tests.GroupBy(t => t.Nom).Select(g => $"{g.Key} : {g.Sum(t => t.Conflits.Count)}"))
                              + $"\n\nÀ donner à Claude, avec le dernier suivi Excel :\n{dialogue.FileName}"
                              + (resultat.Remplaces == 0 ? "" : $"\n\n{resultat.Remplaces} objets des liens sont remplacés par leur copie, dont {resultat.Deplaces} que tu as déplacés ou modifiés.")
                              + (resultat.Incertains == 0 ? "" : $"\n{resultat.Incertains} autres ont peut-être été déplacés : leurs clashs restent, avec l'ID de la copie.")
                              + (resultat.SansOriginal.Count == 0 ? "" : $"\n{resultat.SansOriginal.Count} de tes réseaux n'ont pas d'original reconnu : nouveaux, ou très modifiés.")
                              + (vides.Count == 0 ? "" : "\n\nATTENTION, aucun objet dans cette zone pour : " + string.Join(", ", vides))
                              + (suspect == null ? "" : $"\n\nÀ VÉRIFIER : « {suspect.Key.Element.Name} » (ID {Lecture.Numero(suspect.Key.Element.Id)}) cause {suspect.Count()} clashs à lui seul."),
                ExpandedContent = $"Objets comparés : {string.Join(", ", resultat.Tests.SelectMany(t => new[] { (t.LotA, t.A), (t.LotB, t.B) }).Distinct().Select(x => $"{x.Item1} {x.Item2.Objets.Count}"))}"
                                  + (resultat.SansForme.Count == 0 ? "" : "\nObjets sans volume, non contrôlés : " + string.Join(", ", resultat.SansForme.Select(s => $"{s.Key} {s.Value}")))
                                  + (resultat.Lumieres == 0 ? "" : $"\nVolumes de lumière des luminaires, ignorés : {resultat.Lumieres}")
                                  + (resultat.Demolis == 0 ? "" : $"\nObjets marqués démolis, ignorés : {resultat.Demolis}"),
                CommonButtons = TaskDialogCommonButtons.Close,
            };
            fin.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Ouvrir le dossier");
            if (fin.Show() == TaskDialogResult.CommandLink1)
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{dialogue.FileName}\"") { UseShellExecute = true });
            return Result.Succeeded;
        }
    }
}
