using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace SyntheseTrous
{
    /// <summary>Demande quelles maquettes comparer, et où.</summary>
    public sealed class FenetreChoix : Window
    {
        sealed class Ligne
        {
            public Maquette Maquette = null!;
            public CheckBox Reseau = null!, EnFace = null!;
            public TextBox Lot = null!;
            public TextBlock Nom = null!;
            public List<(P Min, P Max)>? Boites; // seulement dans la maquette ouverte : lire tous les liens serait long
        }

        readonly Dictionary<Maquette, Ligne> toutes = [];
        List<Ligne> lignes = [];
        readonly Grid grille = new();
        readonly List<(string Nom, double Altitude)> niveaux;
        readonly ComboBox bas = new() { Width = 220 }, haut = new() { Width = 220 };
        readonly CheckBox coupe = new() { Margin = new Thickness(0, 10, 0, 0) };
        readonly TextBlock resume = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
        readonly Button lancer = new() { Content = "Lancer", Width = 100, IsDefault = true };

        public List<(Maquette Maquette, string Lot)> Reseaux => Choisies(l => l.Reseau);
        public List<(Maquette Maquette, string Lot)> EnFace => Choisies(l => l.EnFace);
        public (string Nom, double Altitude) Bas => niveaux[bas.SelectedIndex];
        public (string Nom, double Altitude) Haut => niveaux[haut.SelectedIndex];
        public bool Coupe => coupe.IsChecked == true;

        public FenetreChoix(List<Maquette> liens, List<(string Nom, List<Maquette> Parties)> modes, List<string> dechargees, List<(string Nom, double Altitude)> niveaux, string? niveauVue, bool coupePossible, IntPtr revit)
        {
            this.niveaux = niveaux;
            Title = "Détecter les clashs";
            Width = 860;
            SizeToContent = SizeToContent.Height;
            MaxHeight = 800;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            new WindowInteropHelper(this).Owner = revit;

            var souvenirs = Memoire.Lire(Memoire.Chemin);
            foreach (var largeur in new[] { 70.0, 110, 80 }) grille.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(largeur) });
            grille.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Ligne Preparer(Maquette m)
            {
                if (toutes.TryGetValue(m, out var deja)) return deja; // changer de séparation ne fait pas perdre les cases cochées
                var souvenir = souvenirs.Find(s => Memoire.MemeMaquette(s[3], m.Nom));
                var ligne = new Ligne
                {
                    Maquette = m, Reseau = new CheckBox { IsChecked = souvenir?[0] == "1" }, EnFace = new CheckBox { IsChecked = souvenir?[1] == "1" },
                    Lot = new TextBox { Text = souvenir?[2] ?? m.Lot, Width = 65, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 1, 0, 3) },
                    Nom = new TextBlock { Text = m.Libelle, ToolTip = m.Nom, TextTrimming = TextTrimming.CharacterEllipsis }, Boites = m.Ouverte ? Detection.Boites(m) : null,
                };
                ligne.Reseau.Click += (_, _) => Actualiser();
                ligne.EnFace.Click += (_, _) => Actualiser();
                ligne.Lot.TextChanged += (_, _) => Actualiser();
                return toutes[m] = ligne;
            }
            void Remplir(int mode)
            {
                lignes = modes[mode].Parties.Concat(liens).Select(Preparer).ToList();
                grille.Children.Clear();
                grille.RowDefinitions.Clear();
                void Poser(UIElement e, int rang, int colonne) { Grid.SetRow(e, rang); Grid.SetColumn(e, colonne); grille.Children.Add(e); }
                for (var i = 0; i <= lignes.Count; i++) grille.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                foreach (var (titre, colonne) in new[] { ("Réseau", 0), ("Comparer avec", 1), ("Lot", 2), ("Maquette", 3) })
                    Poser(new TextBlock { Text = titre, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) }, 0, colonne);
                for (var i = 0; i < lignes.Count; i++)
                {
                    Poser(lignes[i].Reseau, i + 1, 0);
                    Poser(lignes[i].EnFace, i + 1, 1);
                    Poser(lignes[i].Lot, i + 1, 2);
                    Poser(lignes[i].Nom, i + 1, 3);
                }
                Actualiser();
            }

            foreach (var n in niveaux) { bas.Items.Add(n.Nom); haut.Items.Add(n.Nom); }
            bas.SelectionChanged += (_, _) =>
            {
                // Le niveau courant au-dessus : au moins 2 m plus haut, pour sauter les demi-niveaux.
                var suivant = bas.SelectedIndex < 0 ? -1 : niveaux.FindIndex(n => n.Altitude >= Bas.Altitude + 2);
                haut.SelectedIndex = suivant < 0 ? niveaux.Count - 1 : suivant;
                Actualiser();
            };
            haut.SelectionChanged += (_, _) => Actualiser();
            coupe.Content = coupePossible ? "Seulement dans la zone de coupe de la vue 3D ouverte" : "Seulement dans une zone de coupe (ouvre d'abord une vue 3D avec sa zone de coupe active)";
            coupe.IsEnabled = coupePossible;

            var hauteur = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            TextBlock Texte(string t) => new() { Text = t, Margin = new Thickness(0, 3, 8, 0) };
            hauteur.Children.Add(Texte("Du niveau"));
            hauteur.Children.Add(bas);
            hauteur.Children.Add(Texte("   jusqu'au niveau"));
            hauteur.Children.Add(haut);

            var boutons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            lancer.Click += (_, _) => { Retenir(); DialogResult = true; };
            boutons.Children.Add(lancer);
            boutons.Children.Add(new Button { Content = "Annuler", Width = 100, Margin = new Thickness(10, 0, 0, 0), IsCancel = true });

            var page = new StackPanel { Margin = new Thickness(16) };
            page.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12), Text =
                "Coche les réseaux à contrôler, puis les maquettes avec lesquelles les comparer. Écris le nom court du lot : CVC, PLB, ELE, STR, ARC..." });
            if (modes.Count > 1)
            {
                var separation = new ComboBox { Width = 220 };
                foreach (var m in modes) separation.Items.Add(m.Nom);
                separation.SelectionChanged += (_, _) => Remplir(separation.SelectedIndex);
                separation.SelectedIndex = Decoupage.Choisir(modes, souvenirs);
                var choisir = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12), ToolTip =
                    "Si les réseaux de plusieurs lots sont copiés dans cette maquette, sépare-les pour les comparer entre eux. Corrige ensuite le lot de chaque ligne." };
                choisir.Children.Add(Texte("Séparer les lots copiés dans la maquette ouverte :"));
                choisir.Children.Add(separation);
                page.Children.Add(choisir);
            }
            else Remplir(0);
            page.Children.Add(new ScrollViewer { Content = grille, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            if (dechargees.Count > 0)
                page.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkRed, Margin = new Thickness(0, 8, 0, 0),
                                                  Text = "Liens non chargés, donc non contrôlés : " + string.Join(", ", dechargees) });
            page.Children.Add(hauteur);
            page.Children.Add(new TextBlock { Text = "La dalle du niveau bas est comprise (50 cm sous le niveau).", Foreground = Brushes.Gray, Margin = new Thickness(0, 4, 0, 0) });
            page.Children.Add(coupe);
            page.Children.Add(resume);
            page.Children.Add(boutons);
            Content = page;

            var depart = niveaux.FindIndex(n => n.Nom == niveauVue);
            bas.SelectedIndex = depart < 0 ? 0 : depart;
            Actualiser();
        }

        List<(Maquette, string)> Choisies(Func<Ligne, CheckBox> cases) => lignes.Where(l => cases(l).IsChecked == true).Select(l => (l.Maquette, l.Lot.Text.Trim())).ToList();

        void Actualiser()
        {
            if (bas.SelectedIndex < 0 || haut.SelectedIndex < 0) return;
            var tests = Detection.Apparier(Reseaux, EnFace);
            var zone = Detection.Etage(Bas.Altitude, Haut.Altitude);
            var vides = new List<Maquette>();
            foreach (var l in lignes.Where(l => l.Boites != null))
            {
                var nombre = Detection.Compter(l.Boites!, zone);
                l.Nom.Text = $"{l.Maquette.Libelle}  ({(nombre == 0 ? "aucun objet" : nombre + " objets")} à ce niveau)";
                l.Nom.Foreground = nombre == 0 ? Brushes.Gray : Brushes.Black;
                if (nombre == 0) vides.Add(l.Maquette);
            }
            var conseil = Decoupage.Conseil(Reseaux, EnFace, lignes.Any(l => !l.Maquette.Ouverte), vides);
            var probleme = Reseaux.Concat(EnFace).Any(l => l.Lot == "") ? "Écris le lot de chaque ligne cochée."
                : tests.Count == 0 ? "Coche au moins un réseau et une autre maquette à comparer, d'un autre lot."
                : Haut.Altitude <= Bas.Altitude ? "Le second niveau doit être au-dessus du premier." : null;
            resume.Text = probleme ?? $"{tests.Count} test(s) : {string.Join(", ", tests.Select(t => t.Nom).Distinct())}"
                + (conseil.Texte == "" ? "" : "\n" + conseil.Texte);
            resume.Foreground = probleme == null && !conseil.Alerte ? Brushes.Black : Brushes.DarkRed;
            lancer.IsEnabled = probleme == null;
        }

        void Retenir() => Memoire.Ecrire(Memoire.Chemin, lignes.Where(l => l.Reseau.IsChecked == true || l.EnFace.IsChecked == true || l.Lot.Text.Trim() != "")
            .Select(l => new[] { l.Reseau.IsChecked == true ? "1" : "0", l.EnFace.IsChecked == true ? "1" : "0", l.Lot.Text.Trim(), l.Maquette.Nom }).ToList());
    }

    /// <summary>
    /// Barre de progression sur son propre fil : elle reste vivante pendant que Revit travaille, et ne laisse pas cliquer dans Revit entre-temps.
    /// </summary>
    public sealed class Progression : IDisposable
    {
        readonly Thread fil;
        Dispatcher? dispatcher;
        volatile string texte = "";
        volatile int fait, total = 1;
        volatile bool annule;

        public Progression(string titre)
        {
            using var pret = new ManualResetEventSlim();
            fil = new Thread(() =>
            {
                var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
                var barre = new ProgressBar { Height = 18, Margin = new Thickness(0, 10, 0, 10) };
                var bouton = new Button { Content = "Annuler", Width = 100, HorizontalAlignment = HorizontalAlignment.Right };
                var page = new StackPanel { Margin = new Thickness(16) };
                page.Children.Add(message);
                page.Children.Add(barre);
                page.Children.Add(bouton);
                var fenetre = new Window { Title = titre, Width = 480, SizeToContent = SizeToContent.Height, Topmost = true, ResizeMode = ResizeMode.NoResize,
                                           WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = page };
                void Annuler() { annule = true; bouton.IsEnabled = false; }
                bouton.Click += (_, _) => Annuler();
                fenetre.Closing += (_, e) => { e.Cancel = true; Annuler(); }; // elle se ferme quand Revit s'arrête vraiment
                var horloge = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                horloge.Tick += (_, _) =>
                {
                    message.Text = annule ? "Arrêt en cours..." : total > 1 ? $"{texte} ({fait} sur {total})" : texte;
                    (barre.Maximum, barre.Value, barre.IsIndeterminate) = (Math.Max(1, total), fait, total <= 1);
                };
                horloge.Start();
                dispatcher = Dispatcher.CurrentDispatcher;
                fenetre.Show();
                pret.Set();
                Dispatcher.Run();
            }) { IsBackground = true };
            fil.SetApartmentState(ApartmentState.STA);
            fil.Start();
            pret.Wait();
        }

        public void Avancer(string quoi, int combien, int sur)
        {
            (texte, fait, total) = (quoi, combien, sur);
            if (annule) throw new OperationCanceledException();
        }

        public void Dispose()
        {
            dispatcher?.InvokeShutdown();
            fil.Join(2000);
        }
    }
}
