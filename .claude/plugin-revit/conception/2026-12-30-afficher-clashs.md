# Afficher les clashs dans Revit : conception et plan

Statut : conception approuvée en conversation le 30/12/2026. Construite dans la foulée.

## Pourquoi

La détection et le tri marchent. Il manque le retour dans Revit : voir chaque clash à sa place et passer de l'un à l'autre pour
corriger les réseaux. La personne les modifie dans **une maquette de synthèse où les réseaux sont copiés** ; la structure et
l'architecture peuvent y rester en lien.

## Ce qu'on construit

1. **Détecter dans la maquette ouverte.** Les réseaux copiés sont dans un seul fichier : il faut dire quel objet est de quel lot.
   La fenêtre sépare la maquette ouverte en lignes, chacune avec son lot, modifiable et retenu.
2. **Afficher les clashs.** Lit `suivi-clash.xlsx`, pose un repère par endroit (rouge : à arbitrer, bleu : réservation, rien pour
   à ignorer ; « Tri validé » l'emporte), crée la vue 3D « Synthèse - Clashs » et ouvre une liste qui reste ouverte. Une ligne
   choisie coupe la vue autour du clash et sélectionne les réseaux.
3. **Retirer les repères** avant de diffuser la maquette.
4. **Suivi qui survit à une nouvelle copie** : Revit donne de nouveaux ID aux objets recopiés.

Ne pas faire : déplacer un réseau, comparer un lot avec lui-même, modifier l'Excel depuis Revit.

## Approches

| Approche | Pour | Contre |
|---|---|---|
| Corriger dans la maquette de chaque lot | On corrige le vrai réseau | Un lot à la fois. Pas la méthode de la personne |
| **Corriger dans la maquette où les réseaux sont copiés (choisie)** | Tout au même endroit | À recopier à chaque indice ; détection à étendre |

Lecture du suivi : l'Excel directement, plutôt qu'un fichier de plus. Il porte déjà numéro, tri validé, commentaire, position et ID.

## Choix faits sans demander

- **Séparer les lots** : par nature d'objet (gaines, tuyaux de chauffage, autres tuyaux, incendie, électricité, le reste) ou par
  sous-projet. Les deux sont proposés dans la fenêtre. Par nature d'abord, car copier depuis un lien met tout dans le sous-projet actif.
- Deux objets raccordés l'un à l'autre, un isolant et son tuyau, ou deux morceaux d'une même famille ne sont pas un clash.
- Un lot coché à la fois en lien et dans la maquette ouverte donne une alerte : chaque réseau toucherait son original.
- Endroits d'un même sujet à moins de 50 cm : un seul repère.
- Les sujets « à part » (souvent ARC) ne sont affichés que si la personne dit oui.
- Relancer remplace les repères. Le plugin ne touche qu'à ses propres repères, reconnus par leur signature.

## Contraintes

Revit 2023, 2024, 2025 ; aucune bibliothèque en plus ; textes en français simple, tutoiement ; aucune donnée de projet dans le dépôt.

## Points à surveiller

1. Coordonnées qui ne correspondent pas : ne rien poser et le dire.
2. Suivi ouvert dans Excel, ou enregistré par Excel (textes partagés, cases vides absentes) : il se lit quand même.
3. ID du suivi d'un ancien fichier, qui existe par hasard dans la maquette ouverte : ne pas le croire sans vérifier sa position.
4. Réseau déjà déplacé depuis le rapport : il reste sélectionnable.
5. Maquette ouverte dont le nom contient un code de lot : le lot écrit dans la fenêtre l'emporte.

## Plan

| Étape | Fichiers | Vérifié par |
|---|---|---|
| 1. Séparer la maquette ouverte par lot | `Decoupage.cs`, `Detection.cs`, `Rapport.cs`, `Fenetres.cs`, `Detecter.cs` | `essais/` : tests entre parties, objets raccordés, même lot, souvenirs |
| 2. Lire le suivi et retrouver les positions | `Suivi.cs`, `Lecture.cs` | `essais/` : Excel fabriqué, puis vrai suivi écrit par `tri_clash.py` |
| 3. Repères, vue, liste, retrait | `Marques.cs`, `Liste.cs`, `Plugin.cs`, icônes | compilation sur les 3 versions ; **le reste seulement dans Revit** |
| 4. Suivi après une nouvelle copie, lot de la fenêtre | `tri_clash.py` | `tests/test_plugin.py` |
| 5. Notice et zip | `clashs-revit.md`, `trous-revit.md`, `SKILL.md`, `emballer.sh` | contenu du zip |
