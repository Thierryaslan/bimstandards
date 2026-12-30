# Voir les clashs dans Revit et corriger les réseaux

Le bouton **Afficher les clashs** relit `suivi-clash.xlsx` dans Revit : un repère à l'endroit de chaque clash, et une liste pour passer
de l'un à l'autre. La personne corrige elle-même les réseaux : le plugin n'en déplace aucun. Il est dans le même zip que les deux
autres boutons : l'installation est dans `trous-revit.md`.

**Cette partie n'a pas encore tourné dans un vrai Revit.** Elle compile pour 2023, 2024 et 2025, et la lecture du suivi et le calcul des
positions sont essayés sur une fausse maquette. Au premier usage, fais faire l'essai sur une copie du fichier, ci-dessous.

## Où corriger

Revit ne laisse pas modifier un objet en lien. Il faut donc que les réseaux soient dans la maquette ouverte :

- **copiés dans la maquette de synthèse**, tous, ou seulement ceux à corriger, au fur et à mesure. Dans ce cas les lots restent aussi en
  lien, et chaque copie remplace son original (ci-dessous) ;
- ou la maquette d'un lot, avec les autres en lien.

La structure et l'architecture peuvent rester en lien dans les deux cas. Rappelle à la personne que ses corrections dans une copie
n'arrivent pas toutes seules chez les lots : ils doivent les reprendre dans leur maquette.

## Le déroulé

1. **Détecte dans la maquette où les réseaux sont copiés.** « Séparer les lots copiés dans la maquette ouverte » la découpe en lignes :
   *par nature d'objet* (gaines, tuyaux de chauffage, autres tuyaux, incendie, électricité) ou *par sous-projet*, si les réseaux y
   sont répartis. Puis coche **les mêmes cases à chaque fois** :
   - les lignes « Maquette ouverte », dans **les deux colonnes**, sauf celles qui n'ont « aucun objet à ce niveau » ;
   - les liens des réseaux, comme pour une détection sans copie : par exemple le CVC dans « Réseau », les autres lots et la structure
     dans « Comparer avec » ;
   - **le même nom de lot pour la copie et pour son lien** : `ELE` et `ELE`, pas `SYN_ELE`.

   Si tous les réseaux sont copiés, les liens de ces lots ne servent plus : décoche-les.
2. **Fais trier le rapport** par Claude, avec le dernier suivi. Remplis « Tri validé » dans l'Excel et enregistre.
3. **Clique sur Afficher les clashs**, dans la même maquette, et choisis le suivi. Il peut rester ouvert dans Excel.
4. Rouge : à arbitrer. Bleu : réservation. Rien pour « À ignorer ». « Tri validé » l'emporte sur « Tri proposé ».
5. Clique sur une ligne, ou sur **Suivant** : la vue « Synthèse - Clashs » se coupe autour du clash et les réseaux sont sélectionnés.
   Si la fenêtre dit qu'il n'y a aucun réseau de cette maquette à cet endroit, copie-le depuis le lien, au même emplacement.
   Les deux réseaux d'un clash le sont : reclique sur celui à bouger avant de le déplacer.
6. **Relance la détection** quand tu as fini. Un clash corrigé n'est plus dans le nouveau suivi.
7. **Retirer les repères** avant de diffuser la maquette : repères, matériaux et vue 3D disparaissent.

Relancer « Afficher les clashs » remplace les repères. Ils ne comptent jamais comme des clashs.

## Quand une partie seulement est copiée

Un réseau déplacé dans la maquette ouverte est encore à son ancienne place dans le lien. Le plugin relie donc chaque copie à son original,
d'après la taille, la longueur, le système et la position des extrémités, et ne compte plus l'original. Revit n'en garde aucune trace, et
il change parfois le nom des familles en collant (« Coude » devient « Coude1 ») : le nom ne sert donc que pour un appareil sans taille.
Depuis la version 1.3.2, un appareil (radiateur, ventilo-convecteur) est aussi reconnu si sa famille a changé de nom : par son nom sans le
préfixe du lot (« CVC_Radiateur » et « 1301_GCL_Radiateur »), ou par son volume. Il faut qu'il ait bougé comme les tuyaux ou les gaines copiés avec
lui. Copié seul, il est signalé, et son original reste contrôlé.

| Cas | Ce que fait le plugin |
|---|---|
| Copie sur place, déplacée d'un bloc, rallongée ou coupée en deux | L'original n'est plus compté |
| Plusieurs réseaux identiques à côté, un seul copié. Ou copie changée aux deux bouts, à moins de 50 cm | Les originaux restent, avec « Peut-être l'ancienne place d'un réseau que tu as copié et déplacé (copie ID …) ». À arbitrer |
| Copie déplacée de plus de 2 m, ou changée de taille et déplacée | L'original reste compté : son clash ressort. La copie est dans « sans original reconnu » |
| Copie supprimée | L'original reste compté |

À la fin, la fenêtre donne le nombre d'objets remplacés, et le tri le redit dans les points à vérifier. **Si ce nombre est très loin de ce
que la personne a copié, ne te fie pas au résultat** : demande-lui de vérifier les noms de lots et les cases.

Un rapport qui ne contient que les copies d'un lot, ou dont un côté est vide, ne fait rien sortir du suivi : les sujets vont dans
« Non recontrôlés ». Garde alors le suivi d'avant et refais la détection.

Le rapport XML liste chaque paire dans `<copies>` (ID de la copie, ID de l'original, écart en mm) et les copies sans original : c'est là qu'il
faut regarder si un clash corrigé ressort. La reconnaissance est essayée sur une fausse maquette, avec 216 000 réseaux tirés au hasard : aucun
réseau non copié n'a été écarté pour des déplacements de moins de 60 cm, et chaque copie est reconnue ou signalée. Jusqu'à 4 m, 8 sur 108 000
l'ont été à tort. La version 1.3.0 comparait aussi les noms : dans un vrai projet, elle ratait les familles renommées.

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
- Une copie n'est jamais comparée avec le lien de son propre lot.
- Après une nouvelle copie, Revit change les ID. Le suivi reconnaît alors un clash à son endroit, à 30 cm près, et à ses lots. Un réseau
  déplacé davantage donne un nouveau numéro.
- Chaque clic sur une ligne compte pour un Ctrl+Z.
