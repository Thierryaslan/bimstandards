using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Binding = System.Windows.Data.Binding;
using ComboBox = System.Windows.Controls.ComboBox;

namespace SyntheseTrous
{
    /// <summary>La liste des clashs, qui reste ouverte pendant qu'on travaille dans Revit. Choisir une ligne amène la vue sur le clash.</summary>
    public sealed class FenetreListe : Window, IExternalEventHandler
    {
        /// <summary>Ce qu'affiche une ligne. Des propriétés publiques, pour que WPF les trouve.</summary>
        public sealed class Ligne(Endroit e)
        {
            public Endroit Endroit => e;
            public string Numero => e.Numero;
            public string Tri => e.Sujet.Tri;
            public string Sujet => e.Sujet.Titre;
            public string Lots => e.Sujet.Lots;
            public string Niveau => e.Niveau;
            public string Files => e.Files;
            public string Enfoncement => e.EnfoncementMm is { } mm ? $"{mm} mm" : "";
            public string Commentaire => e.Sujet.Commentaire;
        }

        static FenetreListe? ouverte;
        readonly Document doc;
        readonly string maquette;
        readonly Localisation place;
        readonly List<Ligne> lignes;
        readonly ExternalEvent evenement; // Revit ne se laisse modifier que quand il le décide : on lui demande, il rappelle Execute
        readonly ListView liste = new();
        readonly TextBlock detail = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MinHeight = 34 };
        readonly TextBlock etat = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 6, 0, 0), MinHeight = 34 };
        readonly TextBlock compte = new() { VerticalAlignment = VerticalAlignment.Center };

        public static void Ouvrir(UIApplication app, Document doc, Localisation place, List<Endroit> endroits, string message)
        {
            Fermer();
            ouverte = new FenetreListe(app, doc, place, endroits, message);
            ouverte.Show();
        }

        public static void Fermer() => ouverte?.Close();

        FenetreListe(UIApplication app, Document doc, Localisation place, List<Endroit> endroits, string message)
        {
            (this.doc, this.place, maquette) = (doc, place, doc.Title);
            lignes = endroits.Select(e => new Ligne(e)).ToList();
            evenement = ExternalEvent.Create(this);
            Title = "Clashs à traiter : " + maquette;
            (Width, Height, MinWidth, MinHeight) = (900, 420, 520, 260);
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            new WindowInteropHelper(this).Owner = app.MainWindowHandle;
            Closed += (_, _) => { evenement.Dispose(); if (ouverte == this) ouverte = null; };

            var filtres = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var choix = new List<(ComboBox Liste, Func<Ligne, string, bool> Garde)>();
            void Filtrer()
            {
                var gardees = lignes.Where(l => choix.All(c => c.Liste.SelectedIndex <= 0 || c.Garde(l, (string)c.Liste.SelectedItem))).ToList();
                liste.ItemsSource = gardees;
                compte.Text = $"{gardees.Count} sur {lignes.Count}";
            }
            void Filtre(string tous, IEnumerable<string> valeurs, Func<Ligne, string, bool> garde)
            {
                var c = new ComboBox { Width = 170, Margin = new Thickness(0, 0, 8, 0) };
                c.Items.Add(tous);
                foreach (var v in valeurs.Where(v => v != "").Distinct()) c.Items.Add(v);
                c.SelectedIndex = 0;
                c.SelectionChanged += (_, _) => Filtrer();
                choix.Add((c, garde));
                filtres.Children.Add(c);
            }
            static string[] LotsDe(Ligne l) => l.Lots.Split([" / "], StringSplitOptions.None);
            Filtre("Tous les lots", lignes.SelectMany(LotsDe).OrderBy(l => l, StringComparer.CurrentCultureIgnoreCase), (l, v) => LotsDe(l).Contains(v));
            Filtre("Tous les niveaux", lignes.OrderBy(l => l.Endroit.Place.Z).Select(l => l.Niveau), (l, v) => l.Niveau == v);
            Filtre("Tous les tris", lignes.Select(l => l.Tri), (l, v) => l.Tri == v);
            filtres.Children.Add(compte);

            var colonnes = new GridView();
            foreach (var (titre, propriete, largeur) in new[] { ("N°", nameof(Ligne.Numero), 85), ("Tri", nameof(Ligne.Tri), 80), ("Sujet", nameof(Ligne.Sujet), 270), ("Lots", nameof(Ligne.Lots), 80),
                         ("Niveau", nameof(Ligne.Niveau), 70), ("Files", nameof(Ligne.Files), 60), ("Enfoncement", nameof(Ligne.Enfoncement), 80), ("Commentaire", nameof(Ligne.Commentaire), 130) })
                colonnes.Columns.Add(new GridViewColumn { Header = titre, Width = largeur, DisplayMemberBinding = new Binding(propriete) });
            (liste.View, liste.SelectionMode) = (colonnes, SelectionMode.Single);
            liste.SelectionChanged += (_, _) => Aller();

            var boutons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            void Bouton(string texte, Action action)
            {
                var b = new Button { Content = texte, Width = 100, Margin = new Thickness(8, 0, 0, 0) };
                b.Click += (_, _) => action();
                boutons.Children.Add(b);
            }
            void Avancer(int pas)
            {
                if (liste.Items.Count == 0) return;
                var rang = liste.SelectedIndex < 0 ? 0 : Math.Max(0, Math.Min(liste.Items.Count - 1, liste.SelectedIndex + pas));
                if (rang == liste.SelectedIndex) return;
                liste.SelectedIndex = rang;
                liste.ScrollIntoView(liste.SelectedItem);
            }
            Bouton("Précédent", () => Avancer(-1));
            Bouton("Suivant", () => Avancer(1));
            Bouton("Recadrer", Aller);
            Bouton("Fermer", Close);

            var page = new DockPanel { Margin = new Thickness(12) };
            DockPanel.SetDock(filtres, Dock.Top);
            foreach (var bas in new UIElement[] { boutons, etat, detail }) DockPanel.SetDock(bas, Dock.Bottom);
            foreach (var e in new UIElement[] { filtres, boutons, etat, detail, liste }) page.Children.Add(e); // la liste, en dernier, prend la place qui reste
            Content = page;
            etat.Text = message;
            Filtrer();
        }

        void Aller()
        {
            if (liste.SelectedItem is not Ligne l) return;
            var s = l.Endroit.Sujet;
            detail.Text = string.Join("   |   ", new[] { $"{l.Numero}  {s.Titre}", s.Trou == "" ? "" : "Trou dans Revit : " + s.Trou, s.Responsable == "" ? "" : "Responsable : " + s.Responsable, s.Commentaire }.Where(t => t != ""));
            etat.Text = "Si la vue ne bouge pas, termine la commande en cours dans Revit (touche Échap).";
            evenement.Raise();
        }

        public string GetName() => "Synthèse : aller au clash";

        /// <summary>Appelé par Revit quand il est prêt.</summary>
        public void Execute(UIApplication app)
        {
            if (liste.SelectedItem is not Ligne l) return;
            try
            {
                if (!doc.IsValidObject) { etat.Text = "Cette maquette a été fermée. Ferme cette liste, puis relance « Afficher les clashs »."; return; }
                var ui = app.ActiveUIDocument;
                if (ui == null || !ui.Document.Equals(doc)) { etat.Text = $"Reviens dans la maquette {maquette}, puis clique sur Recadrer."; return; }
                if (Marques.Vue(doc) is not { } vue) { etat.Text = $"La vue « {Marques.NomVue} » n'existe plus. Relance « Afficher les clashs »."; return; }
                using (var transaction = new Transaction(doc, "Aller au clash " + l.Numero))
                {
                    transaction.Start();
                    Marques.Couper(vue, l.Endroit.Place);
                    transaction.Commit();
                }
                if (ui.ActiveView.Id != vue.Id) ui.ActiveView = vue;
                ui.GetOpenUIViews().FirstOrDefault(v => v.ViewId == vue.Id)?.ZoomToFit();
                var reseaux = place.Reseaux(l.Endroit);
                ui.Selection.SetElementIds(reseaux.Select(e => e.Id).ToList());
                etat.Text = reseaux.Count == 0 ? "Aucun réseau de cette maquette à cet endroit. Pour le corriger, copie-le depuis le lien, au même emplacement. Ou bien il est déjà déplacé."
                    : $"Sélectionné : {string.Join(", ", reseaux.Select(e => $"{e.Category?.Name} {Lecture.Numero(e.Id)}"))}.";
            }
            catch (Exception e) // une erreur ici ne doit jamais remonter dans Revit
            {
                etat.Text = "Revit a refusé : " + e.Message;
            }
        }
    }
}
