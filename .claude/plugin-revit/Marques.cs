using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace SyntheseTrous
{
    /// <summary>
    /// Les repères des clashs et leur vue 3D. Seule partie du plugin qui écrit dans la maquette : elle n'ajoute et ne retire que ce qui est à elle.
    /// </summary>
    public static class Marques
    {
        public const string NomVue = "Synthèse - Clashs";
        const double Rayon = 0.12, DemiCote = 2, DemiHauteur = 1.5; // mètres

        static readonly (string Matiere, Color Couleur) Rouge = ("Clash - À arbitrer", new Color(214, 40, 40)), Bleu = ("Clash - Réservation", new Color(30, 110, 220));

        public static View3D? Vue(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>().FirstOrDefault(v => !v.IsTemplate && v.Name == NomVue);

        static List<ElementId> Posees(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Where(Detection.EstNotreRepere).Select(e => e.Id).ToList();

        static List<Material> Matieres(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>().Where(m => m.Name == Rouge.Matiere || m.Name == Bleu.Matiere).ToList();

        static XYZ EnPieds(P p) => new(p.X / Lecture.Pied, p.Y / Lecture.Pied, p.Z / Lecture.Pied);

        /// <summary>Remplace les repères par ceux-ci. Tout s'annule d'un seul Ctrl+Z.</summary>
        public static View3D Poser(Document doc, List<Endroit> endroits)
        {
            using var transaction = new Transaction(doc, "Afficher les clashs");
            transaction.Start();
            if (Posees(doc) is { Count: > 0 } anciennes) doc.Delete(anciennes);

            var categorie = new ElementId(BuiltInCategory.OST_GenericModel);
            var connues = Matieres(doc);
            var matieres = new[] { Rouge, Bleu }.ToDictionary(m => m, m =>
            {
                var matiere = connues.Find(c => c.Name == m.Matiere) ?? (Material)doc.GetElement(Material.Create(doc, m.Matiere));
                matiere.Color = m.Couleur;
                return matiere.Id;
            });
            foreach (var e in endroits)
            {
                var repere = DirectShape.CreateElement(doc, categorie);
                repere.ApplicationId = Detection.Signature;
                repere.ApplicationDataId = e.Numero;
                repere.SetShape([Boule(EnPieds(e.Place), matieres[e.Sujet.Tri == Sujet.Reservation ? Bleu : Rouge])]);
                repere.SetName("Clash " + e.Numero);
                repere.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set($"{e.Numero} | {e.Sujet.Tri} | {e.Sujet.Titre}");
            }
            var vue = Vue(doc) ?? Creer(doc, categorie);
            vue.IsSectionBoxActive = false; // au départ, tout le bâtiment
            transaction.Commit();
            return vue;
        }

        static Solid Boule(XYZ centre, ElementId matiere)
        {
            const double r = Rayon / Lecture.Pied;
            var arc = Arc.Create(centre - XYZ.BasisZ * r, centre + XYZ.BasisZ * r, centre + XYZ.BasisX * r);
            var profil = CurveLoop.Create([arc, Line.CreateBound(arc.GetEndPoint(1), arc.GetEndPoint(0))]);
            return GeometryCreationUtilities.CreateRevolvedGeometry(new Frame(centre, XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ), [profil], 0, 2 * Math.PI,
                                                                    new SolidOptions(matiere, ElementId.InvalidElementId));
        }

        /// <summary>Une vue où l'on voit les repères à travers les objets. Ses réglages ne sont plus touchés ensuite : la personne peut les changer.</summary>
        static View3D Creer(Document doc, ElementId reperes)
        {
            var type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(t => t.ViewFamily == ViewFamily.ThreeDimensional);
            var vue = View3D.CreateIsometric(doc, type.Id);
            if (vue.ViewTemplateId != ElementId.InvalidElementId) vue.ViewTemplateId = ElementId.InvalidElementId; // un gabarit bloquerait les réglages
            vue.Name = NomVue;
            vue.Discipline = ViewDiscipline.Coordination;
            vue.DetailLevel = ViewDetailLevel.Fine;
            vue.DisplayStyle = DisplayStyle.ShadingWithEdges;
            foreach (var c in Detection.CategoriesControlees)
            {
                var id = new ElementId(c);
                if (c != BuiltInCategory.OST_GenericModel && vue.IsCategoryOverridable(id))
                    vue.SetCategoryOverrides(id, new OverrideGraphicSettings().SetSurfaceTransparency(Detection.EstEpais(c) ? 80 : 50));
            }
            if (vue.CanCategoryBeHidden(reperes)) vue.SetCategoryHidden(reperes, false);
            return vue;
        }

        /// <summary>Coupe la vue autour d'un clash. Dans une transaction.</summary>
        public static void Couper(View3D vue, P place)
        {
            var demi = new P(DemiCote, DemiCote, DemiHauteur);
            vue.SetSectionBox(new BoundingBoxXYZ { Min = EnPieds(place - demi), Max = EnPieds(place + demi) });
            vue.IsSectionBoxActive = true;
        }

        public static int Compter(Document doc) => Posees(doc).Count;

        /// <summary>Retire les repères, leurs matériaux et leur vue. Renvoie false si la vue reste, faute d'une autre vue ouverte.</summary>
        public static bool Retirer(UIDocument ui)
        {
            var doc = ui.Document;
            var vue = Vue(doc);
            if (vue != null && ui.ActiveView.Id == vue.Id) // Revit refuse de supprimer la vue où l'on est
            {
                if (ui.GetOpenUIViews().Select(v => doc.GetElement(v.ViewId)).OfType<View>().FirstOrDefault(v => v.Id != vue.Id) is { } autre) ui.ActiveView = autre;
                else vue = null;
            }
            var restante = vue == null && Vue(doc) != null;
            using var transaction = new Transaction(doc, "Retirer les repères des clashs");
            transaction.Start();
            List<ElementId> aRetirer = [.. Posees(doc), .. Matieres(doc).Select(m => m.Id), .. vue == null ? [] : new[] { vue.Id }];
            if (aRetirer.Count > 0) doc.Delete(aRetirer);
            transaction.Commit();
            return !restante;
        }
    }
}
