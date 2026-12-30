# Voir les clashs dans Revit et corriger les réseaux

Le bouton **Afficher les clashs** relit `suivi-clash.xlsx` dans Revit : un repère à l'endroit de chaque clash, et une liste pour passer
de l'un à l'autre. La personne corrige elle-même les réseaux : le plugin n'en déplace aucun. Il est dans le même zip que les deux
autres boutons : l'installation est dans `trous-revit.md`.

**Cette partie n'a pas encore tourné dans un vrai Revit.** Elle compile pour 2023, 2024 et 2025, et la lecture du suivi et le calcul des
positions sont essayés sur une fausse maquette. Au premier usage, fais faire l'essai sur une copie du fichier, ci-dessous.

## Où corriger

Revit ne laisse pas modifier un objet en lien. Il faut donc que les réseaux soient dans la maquette ouverte :

- **copiés dans la maquette de synthèse** : tous les lots au même endroit. À recopier à chaque nouvel indice ;
- ou la maquette d'un lot, avec les autres en lien.

La structure et l'architecture peuvent rester en lien dans les deux cas. Rappelle à la personne que ses corrections dans une copie
n'arrivent pas toutes seules chez les lots : ils doivent les reprendre dans leur maquette.

## Le déroulé

1. **Détecte dans la maquette où les réseaux sont copiés.** « Séparer les lots copiés dans la maquette ouverte » la découpe en lignes :
   *par nature d'objet* (gaines, tuyaux de chauffage, autres tuyaux, incendie, électricité) ou *par sous-projet*, si les réseaux y
   sont répartis. Corrige le lot de chaque ligne et coche-la dans les deux colonnes pour comparer les lots entre eux. Coche aussi la
   structure en lien. **Ne coche pas** le lien d'un lot déjà copié : chaque réseau toucherait son original, et la fenêtre le signale.
2. **Fais trier le rapport** par Claude, avec le dernier suivi. Remplis « Tri validé » dans l'Excel et enregistre.
3. **Clique sur Afficher les clashs**, dans la même maquette, et choisis le suivi. Il peut rester ouvert dans Excel.
4. Rouge : à arbitrer. Bleu : réservation. Rien pour « À ignorer ». « Tri validé » l'emporte sur « Tri proposé ».
5. Clique sur une ligne, ou sur **Suivant** : la vue « Synthèse - Clashs » se coupe autour du clash et les réseaux sont sélectionnés.
   Les deux réseaux d'un clash le sont : reclique sur celui à bouger avant de le déplacer.
6. **Relance la détection** quand tu as fini. Un clash corrigé n'est plus dans le nouveau suivi.
7. **Retirer les repères** avant de diffuser la maquette : repères, matériaux et vue 3D disparaissent.

Relancer « Afficher les clashs » remplace les repères. Ils ne comptent jamais comme des clashs.

## Essayer la première fois

Sur une copie de la maquette : affiche le suivi, clique sur trois lignes, vérifie que le repère est bien sur le conflit et que le bon réseau
est sélectionné. Retire les repères, puis cherche « Clash - » dans les matériaux : il ne doit rien rester. En cas d'erreur, demande une
capture de la fenêtre, détails ouverts.

## Ce que dit la fenêtre

| Message | Sens |
|---|---|
| Les positions du suivi ne tombent pas sur les objets | Autre maquette, liens déchargés, ou coordonnées partagées changées depuis. Rien n'est posé |
| Aucun objet du suivi n'existe dans cette maquette | Suivi d'un autre projet, ou réseaux recopiés depuis : relance la détection et le tri |
| Clashs qui ne touchent plus leurs objets | Réseaux déjà déplacés, ou suivi ancien. Les repères restent à l'ancien endroit |
| Si la vue ne bouge pas | Une commande est en cours dans Revit : touche Échap |

## Limites

- Le repère montre l'endroit du clash au moment de la détection. Il ne suit pas le réseau et ne disparaît pas quand le clash est réglé.
- Tant qu'ils ne sont pas retirés, les repères se voient aussi dans les autres vues : plans, coupes, feuilles.
- Deux réseaux d'un même lot ne sont pas comparés entre eux. Deux réseaux raccordés l'un à l'autre non plus.
- *Par nature d'objet*, un tuyau sans système Revit part avec la plomberie, et un ballon ou une pompe avec le CVC. Si c'est faux pour
  ce projet, range les réseaux dans un sous-projet par lot et choisis *par sous-projet*.
- Après une nouvelle copie, Revit change les ID. Le suivi reconnaît alors un clash à son endroit, à 30 cm près, et à ses lots. Un réseau
  déplacé davantage donne un nouveau numéro.
- Chaque clic sur une ligne compte pour un Ctrl+Z.
