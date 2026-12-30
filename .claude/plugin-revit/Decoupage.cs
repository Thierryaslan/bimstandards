using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SyntheseTrous
{
    /// <summary>
    /// Quand les réseaux de tous les lots sont copiés dans la même maquette, le fichier ne dit plus le lot.
    /// Sépare alors la maquette ouverte en parties, par nature d'objet ou par sous-projet : la personne donne le lot de chacune.
    /// </summary>
    public static class Decoupage
    {
        public const string Separateur = " › ";
        const int Gaines = 0, Chauffage = 1, Tuyaux = 2, Incendie = 3, Electricite = 4, Reste = 5;

        static readonly (string Nom, string Lot)[] Natures =
        [
            ("gaines et équipements de CVC", "CVC"), ("tuyaux de chauffage et de climatisation", "CVC"), ("autres tuyaux et sanitaires", "PLB"),
            ("protection incendie", "SPK"), ("électricité", "ELE"), ("murs, dalles et autres objets", ""),
        ];

        static readonly Dictionary<BuiltInCategory, int> ParCategorie = new[]
        {
            (Gaines, new[] { BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_DuctTerminal,
                BuiltInCategory.OST_FlexDuctCurves, BuiltInCategory.OST_DuctInsulations, BuiltInCategory.OST_FabricationDuctwork, BuiltInCategory.OST_MechanicalEquipment }),
            (Tuyaux, new[] { BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_FlexPipeCurves,
                BuiltInCategory.OST_PipeInsulations, BuiltInCategory.OST_FabricationPipework, BuiltInCategory.OST_PlumbingFixtures }),
            (Incendie, new[] { BuiltInCategory.OST_Sprinklers }),
            (Electricite, new[] { BuiltInCategory.OST_CableTray, BuiltInCategory.OST_CableTrayFitting, BuiltInCategory.OST_Conduit, BuiltInCategory.OST_ConduitFitting,
                BuiltInCategory.OST_ElectricalEquipment, BuiltInCategory.OST_ElectricalFixtures, BuiltInCategory.OST_LightingFixtures, BuiltInCategory.OST_LightingDevices,
                BuiltInCategory.OST_DataDevices, BuiltInCategory.OST_CommunicationDevices, BuiltInCategory.OST_FireAlarmDevices, BuiltInCategory.OST_SecurityDevices,
                BuiltInCategory.OST_NurseCallDevices, BuiltInCategory.OST_TelephoneDevices, BuiltInCategory.OST_FabricationContainment }),
        }.SelectMany(x => x.Item2.Select(c => (Categorie: c, Nature: x.Item1))).ToDictionary(x => x.Categorie, x => x.Nature);

        public static bool EstReseau(BuiltInCategory c) => ParCategorie.ContainsKey(c);

        /// <summary>Un isolant suit le tuyau ou la gaine qu'il entoure.</summary>
        static Element Hote(Element e) => e is InsulationLiningBase i && e.Document.GetElement(i.HostElementId) is { } hote ? hote : e;

        static int Nature(Element objet)
        {
            var e = Hote(objet);
            if (!ParCategorie.TryGetValue(Detection.Categorie(e), out var nature)) return Reste;
            if (nature != Tuyaux || e.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() is not { } id) return nature;
            return (e.Document.GetElement(id) as MEPSystemType)?.SystemClassification switch
            {
                MEPSystemClassification.SupplyHydronic or MEPSystemClassification.ReturnHydronic => Chauffage,
                MEPSystemClassification.FireProtectWet or MEPSystemClassification.FireProtectDry or MEPSystemClassification.FireProtectPreaction
                    or MEPSystemClassification.FireProtectOther => Incendie,
                _ => Tuyaux,
            };
        }

        /// <summary>Les façons de séparer la maquette ouverte, la plus vraisemblable d'abord. « ne pas séparer » en fait toujours partie.</summary>
        public static List<(string Nom, List<Maquette> Parties)> Modes(Maquette ouverte)
        {
            var doc = ouverte.Doc;
            var objets = Detection.Controles(doc).Select(e => (Nature: Nature(e), SousProjet: doc.IsWorkshared ? e.WorksetId.IntegerValue : 0)).ToList();
            var reseaux = objets.Where(o => o.Nature != Reste).ToList();
            Maquette Partie(string nom, string lot, Func<Element, bool> garde) => new(doc, ouverte.Nom + Separateur + nom, null, ouverte) { Lot = lot, Garde = garde };

            var entier = ("ne pas séparer", new List<Maquette> { ouverte });
            var modes = new List<(string, List<Maquette>)>();
            var natures = objets.Select(o => o.Nature).Distinct().OrderBy(n => n).ToList();
            if (reseaux.Count > 0 && natures.Count > 1)
                modes.Add(("par nature d'objet", natures.Select(n => Partie(Natures[n].Nom, Natures[n].Lot, e => Nature(e) == n)).ToList()));
            // Copier depuis un lien met tout dans le sous-projet actif : les sous-projets ne servent que si les réseaux y sont répartis.
            if (reseaux.Select(o => o.SousProjet).Distinct().Count() > 1)
                modes.Add(("par sous-projet", new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset).ToWorksets()
                    .Where(w => objets.Any(o => o.SousProjet == w.Id.IntegerValue)).OrderBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(w => { var n = w.Id.IntegerValue; return Partie("sous-projet " + w.Name, Memoire.DevinerLot(w.Name), e => e.WorksetId.IntegerValue == n); }).ToList()));
            // La maquette d'un seul lot porte son code dans son nom, ou n'a que des réseaux de ce lot.
            var plusieursLots = ouverte.Lot == "" && reseaux.Select(o => Natures[o.Nature].Lot).Distinct().Count() > 1;
            modes.Insert(plusieursLots ? modes.Count : 0, entier);
            return modes;
        }

        /// <summary>La séparation choisie la dernière fois pour cette maquette, sinon la plus vraisemblable.</summary>
        public static int Choisir(List<(string Nom, List<Maquette> Parties)> modes, List<string[]> souvenirs) =>
            souvenirs.Select(s => modes.FindIndex(m => m.Parties.Any(p => Memoire.MemeMaquette(s[3], p.Nom)))).Where(i => i >= 0).FirstOrDefault();

        /// <summary>Ce qu'il faut savoir avant de lancer. « desLiens » : la maquette a des liens qu'on pourrait cocher. « vides » : les lignes sans objet à ce niveau.</summary>
        public static (string Texte, bool Alerte) Conseil(List<(Maquette Maquette, string Lot)> reseaux, List<(Maquette Maquette, string Lot)> enFace, bool desLiens, List<Maquette> vides)
        {
            var toutes = reseaux.Concat(enFace).ToList();
            if (toutes.Select(c => c.Maquette).Distinct().Where(vides.Contains).Select(m => $"« {m.Libelle} »").ToList() is { Count: > 0 } inutiles)
                return ($"ATTENTION : aucun objet à ce niveau dans {string.Join(", ", inutiles)}. Cette ligne ne contrôle rien : coches-en une autre.", true);
            if (desLiens && toutes.All(c => c.Maquette.Ouverte))
                return ("ATTENTION : tes copies ne sont comparées qu'entre elles. Coche aussi les liens dans « Comparer avec », sinon les réseaux que tu n'as pas copiés ne sont pas contrôlés.", true);
            // « SYN_ELE » pour les copies et « ELE » pour le lien : chaque copie toucherait son original.
            var seules = toutes.Where(c => c.Maquette.Ouverte && c.Lot != "" && !toutes.Any(l => !l.Maquette.Ouverte && l.Lot.Equals(c.Lot, StringComparison.OrdinalIgnoreCase))).Select(c => c.Lot).Distinct().ToList();
            if (desLiens && seules.Count > 0)
                return ($"ATTENTION : aucun lien coché n'a le lot {string.Join(", ", seules)}. Coche aussi le lien de ce lot, et écris le même nom de lot sur les deux lignes.", true);
            var doubles = EnDouble(toutes);
            if (doubles.Count == 0) return ("", false);
            var copies = toutes.Where(c => c.Maquette.Ouverte).Select(c => c.Maquette).ToList();
            return copies.All(m => reseaux.Any(c => c.Maquette == m) && enFace.Any(c => c.Maquette == m)) ? ($"{string.Join(", ", doubles)} : tes copies remplacent leur original du lien.", false)
                : ("ATTENTION : coche les lignes « Maquette ouverte » dans les deux colonnes. Sinon, un réseau que tu as déplacé compte encore à son ancienne place.", true);
        }

        /// <summary>Lots cochés à la fois dans la maquette ouverte et dans un lien.</summary>
        public static List<string> EnDouble(IEnumerable<(Maquette Maquette, string Lot)> choisies)
        {
            var parLot = choisies.Where(c => c.Lot != "").ToLookup(c => c.Maquette.Ouverte, c => c.Lot);
            return parLot[true].Distinct(StringComparer.OrdinalIgnoreCase).Where(l => parLot[false].Contains(l, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>Raccordés l'un à l'autre, ou morceaux du même objet : ils se touchent normalement.</summary>
        public static bool Relies(Element x, Element y)
        {
            static Element Racine(Element e) { while (e is FamilyInstance { SuperComponent: { } parent }) e = parent; return e; }
            static ConnectorManager? Connecteurs(Element e) => e is MEPCurve c ? c.ConnectorManager : (e as FamilyInstance)?.MEPModel?.ConnectorManager;
            var (a, b) = (Hote(x), Hote(y));
            if (Racine(a).Id == Racine(b).Id) return true;
            try { return Connecteurs(a) is { } raccords && raccords.Connectors.Cast<Connector>().Any(c => c.AllRefs.Cast<Connector>().Any(r => r.Owner?.Id == b.Id)); }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { return false; } // raccord illisible : mieux vaut un clash de trop qu'une détection arrêtée
        }
    }
}
