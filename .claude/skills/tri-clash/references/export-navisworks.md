# Exporter le rapport depuis Navisworks Manage

Seule la version **Manage** a le Clash Detective. Les noms de menus peuvent varier un peu selon la version et la langue.

1. Dans le Clash Detective, clique sur **Tout mettre à jour** (Update All) pour relancer les tests.
2. Ouvre l'onglet **Rapport** (Report).
3. Dans **Contenu** (Contents), coche au minimum :
   - ID de l'élément (Item ID)
   - Chemin de l'élément (Item Path)
   - Nom du calque (Layer Name)
   - Emplacement du quadrillage (Grid Location)
   - Point de clash (Clash Point)
   - Distance et Statut (Distance, Status)
   - Groupe de clashs (Clash Group), si des groupes existent
4. Dans les statuts à inclure, laisse **Nouveau, Actif, Révisé, Approuvé et Résolu**.
   Sans « Résolu », l'outil ne peut pas confirmer qu'un clash est réglé. Fais donc le rapport avant de cliquer sur
   **Compacter** (Compact), qui supprime les clashs résolus.
5. Si des groupes existent, choisis d'inclure les clashs individuels, et pas seulement les en-têtes de groupe.
6. **Type de rapport** : tous les tests, combinés. **Format** : XML.
7. Clique sur **Écrire le rapport** (Write Report).

## Conseils

- Garde les mêmes noms de tests d'une fois à l'autre : ils servent à reconnaître les clashs.
- Mets le code du lot dans le nom des fichiers : `PROJET_CVC_R25.nwc`.
- Si les ID d'éléments manquent, vérifie que l'export NWC depuis Revit convertit les ID d'éléments.
- « Exporter les tests de clash » donne aussi un XML, mais il contient les réglages et pas les résultats.
