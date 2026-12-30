using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.DB;

namespace SyntheseTrous
{
    /// <summary>La maquette ouverte, ou une maquette en lien.</summary>
    /// <remarks>« entiere » : si celle-ci n'est qu'une partie de la maquette ouverte (voir Decoupage), la maquette complète.</remarks>
    public sealed class Maquette(Document doc, string nom, Transform? position, Maquette? entiere = null)
    {
        public readonly Document Doc = doc;
        public readonly string Nom = nom;       // le même que dans Navisworks : « PRJ_CVC.rvt : 53 : emplacement »
        public readonly bool Ouverte = position == null;
        public Maquette Entiere => entiere ?? this;
        public Func<Element, bool>? Garde;      // les objets de cette partie
        public string Lot = Memoire.DevinerLot(nom); // proposé, la personne peut le changer
        public string Libelle => entiere != null ? "Maquette ouverte : " + Nom.Substring(entiere.Nom.Length + Decoupage.Separateur.Length) : Ouverte ? $"{Nom} (maquette ouverte)" : Nom;
        public List<Objet> Objets = [];
        public P Placer(XYZ p) => Lecture.EnMetres(position == null ? p : position.OfPoint(p)); // dans la maquette ouverte
    }

    public sealed class Objet(Element element, Maquette maquette, P min, P max)
    {
        public readonly Element Element = element;
        public readonly Maquette Maquette = maquette;
        public readonly P Min = min, Max = max;
        public readonly BuiltInCategory Categorie = Detection.Categorie(element);
        public Maillage? Forme;
        public Objet? Copie;         // dans un lien : le réseau de la maquette ouverte qui en est la copie (voir Copies)
        public bool CopieSure;       // sinon, seulement possible
        public readonly SortedSet<string> SousCategories = new(StringComparer.CurrentCulture); // de quoi reconnaître un volume qui n'est pas de la matière
    }

    /// <summary>Ce qu'on contrôle : entre deux altitudes et, si on veut, dans la zone de coupe d'une vue 3D.</summary>
    public sealed class Zone(double bas, double haut, P centre = default, P[]? demiCotes = null)
    {
        public readonly double Bas = bas, Haut = haut;
        IEnumerable<P> Coins => from i in new[] { -1, 1 } from j in new[] { -1, 1 } from k in new[] { -1, 1 }
                                select centre + demiCotes![0] * i + demiCotes[1] * j + demiCotes[2] * k;

        public bool Touche(P min, P max)
        {
            if (max.Z < Bas || min.Z > Haut) return false;
            if (demiCotes == null) return true;
            var (a, b) = Maillage.Boite(Coins);
            return min.X <= b.X && a.X <= max.X && min.Y <= b.Y && a.Y <= max.Y && min.Z <= b.Z && a.Z <= max.Z;
        }

        public Zone Elargie(double marge) => new(Bas - marge, Haut + marge, centre, demiCotes?.Select(d => d * (1 + marge / d.Norme)).ToArray());

        public bool Contient(P p) => p.Z >= Bas && p.Z <= Haut
            && (demiCotes == null || demiCotes.All(d => Math.Abs((p - centre).Scalaire(d)) <= d.Scalaire(d)));

        /// <summary>Contour vu de dessus. Vide si la zone n'est limitée qu'en hauteur.</summary>
        public List<P> Contour => demiCotes == null ? [] : [centre - demiCotes[0] - demiCotes[1], centre + demiCotes[0] - demiCotes[1],
                                                            centre + demiCotes[0] + demiCotes[1], centre - demiCotes[0] + demiCotes[1]];

        public (double Bas, double Haut) Altitudes => demiCotes == null ? (Bas, Haut)
            : (Math.Max(Bas, Coins.Min(p => p.Z)), Math.Min(Haut, Coins.Max(p => p.Z)));
    }

    public sealed class Conflit
    {
        public Objet A = null!, B = null!;
        public Contact Contact = null!;
        public Passage? Passage;     // seulement dans un mur, un sol, une poutre...
        public string Repere = "", Niveau = "";
    }

    public sealed class Test
    {
        public string LotA = "", LotB = "";
        public Maquette A = null!, B = null!;
        public List<Conflit> Conflits = [];
        public string Nom => $"{LotA} vs {LotB}";
    }

    public sealed class Resultat
    {
        public List<Test> Tests = [];
        public Dictionary<string, int> SansForme = [];  // catégorie -> nombre d'objets sans volume, donc non contrôlés
        public int Lumieres;                            // volumes de lumière des luminaires, ignorés
        public int Demolis;                             // objets marqués démolis, ignorés
        public List<(Objet Original, double Ecart)> Liens = []; // chaque original relié à sa copie, et la distance entre les deux en mètres
        public List<Objet> SansOriginal = [];           // copies dont l'original n'est pas reconnu : nouveau réseau, ou original encore compté
        public int Remplaces, Deplaces, Incertains;     // réseaux d'un lien remplacés par leur copie, dont déplacés ; et ceux dont on doute
        public List<string> Trous = [];                 // une liste au format de « Lister les trous » par maquette touchée
    }

    /// <summary>Cherche les conflits entre les maquettes en lien. Ne modifie rien.</summary>
    public static class Detection
    {
        static readonly BuiltInCategory[] Epaisses =
        [
            BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_Roofs, BuiltInCategory.OST_Ceilings,
            BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns,
        ];

        // Ni pièces, ni espaces, ni réservations : ce ne sont pas des objets à construire.
        static readonly BuiltInCategory[] Categories =
        [
            .. Epaisses,
            BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_DuctTerminal,
            BuiltInCategory.OST_FlexDuctCurves, BuiltInCategory.OST_DuctInsulations, BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_PipeFitting,
            BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_FlexPipeCurves, BuiltInCategory.OST_PipeInsulations, BuiltInCategory.OST_MechanicalEquipment,
            BuiltInCategory.OST_PlumbingFixtures, BuiltInCategory.OST_Sprinklers, BuiltInCategory.OST_CableTray, BuiltInCategory.OST_CableTrayFitting,
            BuiltInCategory.OST_Conduit, BuiltInCategory.OST_ConduitFitting, BuiltInCategory.OST_ElectricalEquipment, BuiltInCategory.OST_ElectricalFixtures,
            BuiltInCategory.OST_LightingFixtures, BuiltInCategory.OST_LightingDevices, BuiltInCategory.OST_DataDevices, BuiltInCategory.OST_CommunicationDevices,
            BuiltInCategory.OST_FireAlarmDevices, BuiltInCategory.OST_SecurityDevices, BuiltInCategory.OST_NurseCallDevices, BuiltInCategory.OST_TelephoneDevices,
            BuiltInCategory.OST_FabricationDuctwork, BuiltInCategory.OST_FabricationPipework, BuiltInCategory.OST_FabricationContainment,
            BuiltInCategory.OST_FabricationHangers, BuiltInCategory.OST_SpecialityEquipment, BuiltInCategory.OST_GenericModel,
            BuiltInCategory.OST_Stairs, BuiltInCategory.OST_StairsRailing, BuiltInCategory.OST_Ramps, BuiltInCategory.OST_Doors, BuiltInCategory.OST_Windows,
            BuiltInCategory.OST_CurtainWallPanels, BuiltInCategory.OST_CurtainWallMullions, BuiltInCategory.OST_Casework, BuiltInCategory.OST_Furniture,
            BuiltInCategory.OST_StructConnections,
        ];

        /// <summary>Marque les repères posés par « Afficher les clashs » : ce ne sont pas des objets à construire.</summary>
        public const string Signature = "SyntheseTrous.Clash";
        public static bool EstNotreRepere(Element e) => e is DirectShape { ApplicationId: Signature };

        public static IEnumerable<BuiltInCategory> CategoriesControlees => Categories;

        public static bool EstEpais(BuiltInCategory c) => Epaisses.Contains(c);

        public static BuiltInCategory Categorie(Element e) => e.Category == null ? BuiltInCategory.INVALID : (BuiltInCategory)Lecture.Numero(e.Category.Id);

        /// <summary>La maquette ouverte, puis ses liens chargés. Les autres liens sont nommés à part.</summary>
        public static (List<Maquette> Chargees, List<string> Dechargees) Maquettes(Document doc)
        {
            var chargees = new List<Maquette> { new(doc, doc.Title, null) };
            var dechargees = new List<string>();
            foreach (var lien in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).ToElements().OfType<RevitLinkInstance>().OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase))
                if (lien.GetLinkDocument() is { } d) chargees.Add(new(d, lien.Name, lien.GetTotalTransform()));
                else dechargees.Add(lien.Name);
            return (chargees, dechargees);
        }

        /// <summary>Niveaux de la maquette ouverte ou, si elle n'en a pas, du lien qui en a le plus. Du plus bas au plus haut.</summary>
        public static List<(string Nom, double Altitude)> Niveaux(List<Maquette> maquettes) => LesPlusComplets(maquettes, m =>
            new FilteredElementCollector(m.Doc).OfClass(typeof(Level)).ToElements().OfType<Level>()
                .Select(n => (n.Name, Altitude: m.Placer(new XYZ(0, 0, n.ProjectElevation)).Z)).OrderBy(n => n.Altitude).ToList());

        static List<T> LesPlusComplets<T>(List<Maquette> maquettes, Func<Maquette, List<T>> lire)
        {
            var ici = lire(maquettes[0]);
            return ici.Count > 1 ? ici : maquettes.Skip(1).Select(lire).Prepend(ici).OrderByDescending(l => l.Count).First();
        }

        static Quadrillage Files(List<Maquette> maquettes) => new(LesPlusComplets(maquettes, m =>
            new FilteredElementCollector(m.Doc).OfClass(typeof(Grid)).ToElements().OfType<Grid>().Where(g => g.Curve is Line)
                .Select(g => (g.Name, m.Placer(g.Curve.GetEndPoint(0)), m.Placer(g.Curve.GetEndPoint(1)))).ToList()));

        public static (P Min, P Max)? Boite(Maquette m, Element e)
        {
            if (e.get_BoundingBox(null) is not { } b) return null;
            return Maillage.Boite(from x in new[] { b.Min.X, b.Max.X } from y in new[] { b.Min.Y, b.Max.Y } from z in new[] { b.Min.Z, b.Max.Z }
                                  select m.Placer(new XYZ(x, y, z)));
        }

        /// <summary>Tout ce qui se construit dans cette maquette.</summary>
        public static IEnumerable<Element> Controles(Document doc) =>
            new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(Categories)).WhereElementIsNotElementType().ToElements()
                .Where(e => e.DesignOption is not { IsPrimary: false } && !Reservations.Est(e) && !EstNotreRepere(e));

        const double SousLeNiveau = 0.5; // la dalle du niveau bas est comprise
        public static Zone Etage(double bas, double haut) => new(bas - SousLeNiveau, haut);

        public static List<(P Min, P Max)> Boites(Maquette m) =>
            Controles(m.Doc).Where(e => m.Garde == null || m.Garde(e)).Select(e => Boite(m, e)).Where(b => b != null).Select(b => b!.Value).ToList();
        public static int Compter(List<(P Min, P Max)> boites, Zone zone) => boites.Count(b => zone.Touche(b.Min, b.Max));

        static List<Objet> Lister(Maquette m, Zone zone, ref int demolis)
        {
            var objets = new List<Objet>();
            foreach (var e in Controles(m.Doc))
            {
                if (m.Garde != null && !m.Garde(e)) continue;
                if (Boite(m, e) is not { } b || !zone.Touche(b.Min, b.Max)) continue;
                if (Lecture.Numero(e.DemolishedPhaseId) > 0) demolis++;
                else objets.Add(new(e, m, b.Min, b.Max));
            }
            return objets;
        }

        /// <summary>
        /// Un luminaire contient souvent, en plus de l'appareil, le volume de la lumière qu'il diffuse : plusieurs mètres, caché dans les vues.
        /// </summary>
        static bool EstLumiere(Objet o, GeometryObject objet)
        {
            var styles = new List<GeometryObject> { objet };
            if (objet is Solid solide) styles.AddRange(solide.Faces.Cast<GeometryObject>().Take(1)); // selon les familles, le style est sur le volume ou sur ses faces
            var lumiere = false;
            foreach (var s in styles)
            {
                if ((o.Maquette.Doc.GetElement(s.GraphicsStyleId) as GraphicsStyle)?.GraphicsStyleCategory is not { } categorie) continue;
                if (categorie.Parent != null) o.SousCategories.Add(categorie.Name);
                lumiere |= Lecture.Numero(categorie.Id) == (long)BuiltInCategory.OST_LightingFixtureSource;
            }
            return lumiere;
        }

        public static Maillage? Mailler(Objet o, Options options, ref int lumieres)
        {
            var ignorees = 0;
            var sommets = new List<P>();
            var triangles = new List<int>();
            var ferme = false;
            void Ajouter(IEnumerable<XYZ> points, IEnumerable<int> indices)
            {
                var debut = sommets.Count;
                sommets.AddRange(points.Select(o.Maquette.Placer));
                triangles.AddRange(indices.Select(i => i + debut));
            }
            void AjouterMaille(Mesh m) => Ajouter(m.Vertices, Enumerable.Range(0, m.NumTriangles).SelectMany(i =>
            {
                var t = m.get_Triangle(i);
                return new[] { (int)t.get_Index(0), (int)t.get_Index(1), (int)t.get_Index(2) };
            }));
            void Parcourir(GeometryElement? geometrie)
            {
                foreach (var objet in geometrie ?? Enumerable.Empty<GeometryObject>())
                    if (objet is GeometryInstance instance) Parcourir(instance.GetInstanceGeometry());
                    else if (objet is Mesh or Solid && EstLumiere(o, objet)) ignorees++;
                    else if (objet is Mesh { NumTriangles: > 0 } m) AjouterMaille(m);
                    else if (objet is Solid { Volume: > 0 } solide)
                    {
                        ferme = true;
                        if (Decouper(solide) is not { } decoupe)
                        {
                            foreach (Autodesk.Revit.DB.Face face in solide.Faces) if (face.Triangulate(0.7) is { } f) AjouterMaille(f);
                            continue;
                        }
                        foreach (var c in Enumerable.Range(0, decoupe.ShellComponentCount).Select(decoupe.GetShellComponent))
                            Ajouter(Enumerable.Range(0, c.VertexCount).Select(c.GetVertex), Enumerable.Range(0, c.TriangleCount).SelectMany(i => { var t = c.GetTriangle(i); return new[] { t.VertexIndex0, t.VertexIndex1, t.VertexIndex2 }; }));
                    }
            }
            Parcourir(o.Element.get_Geometry(options));
            lumieres += ignorees;
            return triangles.Count == 0 ? null : new Maillage([.. sommets], [.. triangles], ferme);
        }

        static TriangulatedSolidOrShell? Decouper(Solid solide)
        {
            using var reglage = new SolidOrShellTessellationControls { Accuracy = 0.0005 / Lecture.Pied }; // un tube rond est juste à un demi-millimètre
            try { return SolidUtils.TessellateSolidOrShell(solide, reglage); }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; } // forme trop compliquée : face par face
        }

        /// <summary>Paires d'objets dont les boîtes se touchent, trouvées en rangeant les objets dans des cases de 3 m.</summary>
        public static List<(int A, int B)> Voisins(IReadOnlyList<(P Min, P Max)> a, IReadOnlyList<(P Min, P Max)> b)
        {
            static int Case(double v) => (int)Math.Floor(v / 3);
            var cases = new Dictionary<(int, int), List<int>>();
            for (var j = 0; j < b.Count; j++)
                for (var x = Case(b[j].Min.X); x <= Case(b[j].Max.X); x++)
                    for (var y = Case(b[j].Min.Y); y <= Case(b[j].Max.Y); y++)
                    {
                        if (!cases.TryGetValue((x, y), out var liste)) cases[(x, y)] = liste = [];
                        liste.Add(j);
                    }
            var paires = new List<(int, int)>();
            for (var i = 0; i < a.Count; i++)
            {
                var (min, max) = a[i];
                for (var x = Case(min.X); x <= Case(max.X); x++)
                    for (var y = Case(min.Y); y <= Case(max.Y); y++)
                    {
                        if (!cases.TryGetValue((x, y), out var liste)) continue;
                        foreach (var j in liste)
                        {
                            var (m, n) = b[j];
                            if (min.X > n.X || m.X > max.X || min.Y > n.Y || m.Y > max.Y || min.Z > n.Z || m.Z > max.Z) continue;
                            if (x == Math.Max(Case(min.X), Case(m.X)) && y == Math.Max(Case(min.Y), Case(m.Y))) paires.Add((i, j)); // une seule fois
                        }
                    }
            }
            return paires;
        }

        /// <summary>Les tests à faire. A contre B et B contre A n'en font qu'un, et un lot n'est pas comparé avec lui-même dans une même maquette.</summary>
        /// <summary>
        /// Un lot n'est pas comparé avec lui-même dans la maquette ouverte, ni une copie avec son lot resté en lien : elle toucherait son original.
        /// </summary>
        public static List<Test> Apparier(List<(Maquette Maquette, string Lot)> reseaux, List<(Maquette Maquette, string Lot)> enFace)
        {
            var tests = new List<Test>();
            foreach (var (a, lotA) in reseaux)
                foreach (var (b, lotB) in enFace)
                {
                    if (a == b || (a.Entiere == b.Entiere || a.Ouverte != b.Ouverte) && lotA.Equals(lotB, StringComparison.OrdinalIgnoreCase) || tests.Any(t => t.A == b && t.B == a || t.A == a && t.B == b)) continue;
                    // « PLB vs CVC » après « CVC vs PLB » : le même test, avec d'autres maquettes. Il garde le même nom.
                    tests.Add(tests.Any(t => t.LotA == lotB && t.LotB == lotA) ? new Test { A = b, B = a, LotA = lotB, LotB = lotA } : new Test { A = a, B = b, LotA = lotA, LotB = lotB });
                }
            return tests;
        }

        /// <summary>avancer(texte, fait, total) affiche la progression, et lève OperationCanceledException si on annule.</summary>
        public static Resultat Lancer(List<Maquette> maquettes, List<(Maquette Maquette, string Lot)> reseaux, List<(Maquette Maquette, string Lot)> enFace,
                                      Zone zone, double tolerance, Repere partage, Action<string, int, int> avancer)
        {
            var resultat = new Resultat { Tests = Apparier(reseaux, enFace) };

            var options = new Options { DetailLevel = ViewDetailLevel.Fine };
            var concernees = resultat.Tests.SelectMany(t => new[] { t.A, t.B }).Distinct().ToList();
            for (var i = 0; i < concernees.Count; i++)
            {
                avancer($"Lecture des objets de {concernees[i].Nom}", i, concernees.Count);
                concernees[i].Objets = Lister(concernees[i], zone, ref resultat.Demolis);
            }

            var cotes = resultat.Tests.SelectMany(t => new[] { (Maquette: t.A, Lot: t.LotA), (Maquette: t.B, Lot: t.LotB) }).Distinct().ToList();
            var ailleurs = 0;
            foreach (var (lien, lot) in cotes.Where(c => !c.Maquette.Ouverte))
            {
                avancer($"Copies des réseaux de {lien.Nom}", 0, 1);
                var copies = cotes.Where(c => c.Maquette.Ouverte && c.Lot.Equals(lot, StringComparison.OrdinalIgnoreCase)).SelectMany(c => Lister(c.Maquette, zone.Elargie(2), ref ailleurs)).ToList();
                if (copies.Count > 0) Copies.Relier(lien.Objets, copies, resultat);
            }
            resultat.SansOriginal.RemoveAll(o => !zone.Touche(o.Min, o.Max));
            var testees = new HashSet<(Maquette, Maquette)>(resultat.Tests.SelectMany(t => new[] { (t.A, t.B), (t.B, t.A) }));
            bool Remplace(Objet o, Objet enFace) => o.CopieSure && testees.Contains((o.Copie!.Maquette, enFace.Maquette)); // sa copie est contrôlée à sa place

            var paires = resultat.Tests.SelectMany(t => Voisins(t.A.Objets.Select(o => (o.Min, o.Max)).ToList(), t.B.Objets.Select(o => (o.Min, o.Max)).ToList())
                                                        .Select(p => (Test: t, A: t.A.Objets[p.A], B: t.B.Objets[p.B])))
                                       .Where(p => !Remplace(p.A, p.B) && !Remplace(p.B, p.A)).ToList();
            // Revit ne se lit que d'un seul fil. Le calcul, lui, utilise tous les processeurs.
            var aLire = paires.SelectMany(p => new[] { p.A, p.B }).Distinct().ToList();
            for (var i = 0; i < aLire.Count; i++)
            {
                if (i % 20 == 0) avancer("Lecture des formes", i, aLire.Count);
                try { aLire[i].Forme = Mailler(aLire[i], options, ref resultat.Lumieres); }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { } // illisible : compté juste après
                if (aLire[i].Forme != null) continue;
                var categorie = aLire[i].Element.Category?.Name ?? "";
                resultat.SansForme[categorie] = (resultat.SansForme.TryGetValue(categorie, out var n) ? n : 0) + 1;
            }

            var trouves = new Conflit?[paires.Count];
            var faits = 0;
            try
            {
                Parallel.For(0, paires.Count, i =>
                {
                    var fait = Interlocked.Increment(ref faits);
                    if (fait % 50 == 0) avancer("Calcul des conflits", fait, paires.Count);
                    var (_, a, b) = paires[i];
                    if (a.Forme == null || b.Forme == null) return;
                    var inverse = Epaisses.Contains(a.Categorie) && !Epaisses.Contains(b.Categorie);
                    var (reseau, paroi) = inverse ? (b, a) : (a, b);
                    var contact = Collision.Comparer(reseau.Forme!, paroi.Forme!, tolerance);
                    if (contact == null || !zone.Contient(contact.Point)) return;
                    trouves[i] = new Conflit { A = a, B = b, Contact = contact,
                        Passage = Epaisses.Contains(paroi.Categorie) ? Collision.Traverser(reseau.Forme!, paroi.Forme!, contact) : null };
                });
            }
            catch (AggregateException e) when (e.Flatten().InnerExceptions.Any(x => x is OperationCanceledException))
            {
                throw new OperationCanceledException();
            }

            avancer("Repères et niveaux", 0, 1);
            var files = Files(maquettes);
            var niveaux = Niveaux(maquettes);
            for (var i = 0; i < paires.Count; i++)
            {
                if (trouves[i] is not { } c || c.A.Maquette.Entiere == c.B.Maquette.Entiere && Decoupage.Relies(c.A.Element, c.B.Element)) continue;
                c.Repere = files.Nommer(c.Contact.Point);
                c.Niveau = niveaux.Where(n => n.Altitude <= c.Contact.Point.Z + 0.01).Select(n => n.Nom).LastOrDefault() ?? niveaux.Select(n => n.Nom).FirstOrDefault() ?? "";
                paires[i].Test.Conflits.Add(c);
            }
            foreach (var t in resultat.Tests)
            {
                foreach (var g in t.Conflits.Where(c => c.Passage != null).GroupBy(c => Epaisses.Contains(c.B.Categorie) ? c.B : c.A))
                    Collision.Raccorder(g.Select(c => c.Passage!).ToList());
                t.Conflits = t.Conflits.OrderByDescending(Enfoncement).ThenBy(c => Lecture.Numero(c.A.Element.Id)).ThenBy(c => Lecture.Numero(c.B.Element.Id)).ToList();
            }

            var percees = resultat.Tests.SelectMany(t => t.Conflits).Where(c => c.Passage != null).SelectMany(c => new[] { c.A, c.B })
                                  .Where(o => Lecture.EstParoi(o.Categorie)).Select(o => o.Maquette.Entiere).Distinct().ToList();
            foreach (var m in percees)
            {
                var parois = new List<Paroi>();
                var aRelire = concernees.Where(x => x.Entiere == m).SelectMany(x => x.Objets).Where(o => Lecture.EstParoi(o.Categorie)).ToList();
                for (var i = 0; i < aRelire.Count; i++)
                {
                    if (i % 20 == 0) avancer($"Trous de {m.Nom}", i, aRelire.Count);
                    if (Lecture.Lire(m.Doc, aRelire[i].Element, options) is { } p) parois.Add(p);
                }
                avancer($"Réservations de {m.Nom}", 0, 1);
                var posees = Reservations.Lire(m.Doc, options, e => Boite(m, e) is { } b && zone.Touche(b.Min, b.Max));
                Reservations.Situer(posees, parois);
                P o = partage.Placer(m.Placer(new XYZ(0, 0, 0))), x = partage.Placer(m.Placer(new XYZ(100, 0, 0))), y = partage.Placer(m.Placer(new XYZ(0, 100, 0)));
                var repere = new Repere(o, (x - o) * (0.01 / Lecture.Pied), (y - o) * (0.01 / Lecture.Pied));
                resultat.Trous.Add(Fichier.Json(m.Doc.Title, m.Doc.Application.VersionNumber, new() { ["synthese"] = repere }, parois, posees));
            }
            return resultat;
        }

        /// <summary>Comme dans Navisworks, une traversée compte pour la taille du réseau. Sinon, c'est l'épaisseur commune.</summary>
        public static double Enfoncement(Conflit c) => c.Passage is { Etat: Passage.Oui } p
            ? Math.Max(c.Contact.Profondeur, Math.Max(p.LargeurMm, p.HauteurMm) / 1000.0) : c.Contact.Profondeur;
    }

    /// <summary>Donne le croisement de files le plus proche d'un point.</summary>
    public sealed class Quadrillage
    {
        readonly List<(string Nom, double X, double Y)> croisements = [];

        public Quadrillage(List<(string Nom, P A, P B)> files)
        {
            for (var i = 0; i < files.Count; i++)
                for (var j = 0; j < i; j++)
                {
                    var ((n1, a, b), (n2, c, d)) = (files[i], files[j]);
                    double x1 = b.X - a.X, y1 = b.Y - a.Y, x2 = d.X - c.X, y2 = d.Y - c.Y, l1 = Math.Sqrt(x1 * x1 + y1 * y1), l2 = Math.Sqrt(x2 * x2 + y2 * y2);
                    var det = x1 * y2 - y1 * x2;
                    if (n1 == n2 || Math.Abs(det) < 0.2 * l1 * l2) continue; // presque parallèles
                    double t = ((c.X - a.X) * y2 - (c.Y - a.Y) * x2) / det, u = ((c.X - a.X) * y1 - (c.Y - a.Y) * x1) / det;
                    if (t < -2 / l1 || t > 1 + 2 / l1 || u < -2 / l2 || u > 1 + 2 / l2) continue; // elles ne se croisent pas vraiment
                    var noms = new[] { n1, n2 }.OrderBy(n => n, StringComparer.Ordinal);
                    croisements.Add((string.Join("-", noms), a.X + t * x1, a.Y + t * y1));
                }
        }

        public string Nommer(P p) => croisements.Count == 0 ? ""
            : croisements.OrderBy(c => (c.X - p.X) * (c.X - p.X) + (c.Y - p.Y) * (c.Y - p.Y)).First().Nom;
    }
}
