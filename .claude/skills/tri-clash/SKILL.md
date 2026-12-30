---
name: tri-clash
description: >-
  Trie les clashs pour la synthèse BIM : lit le rapport XML du Clash Detective de Navisworks, ou celui du plugin Revit
  « Détecter les clashs », regroupe les clashs en sujets, les classe (à arbitrer, réservation, à ignorer), compare avec la fois précédente et produit un suivi Excel
  et un compte rendu Word par lot. À utiliser dès que la personne parle de clashs, de conflits entre lots, de rapport
  Navisworks ou Clash Detective, de réunion ou de cellule de synthèse, de suivi de clash d'une semaine à l'autre, ou
  dépose un fichier XML exporté de Navisworks, même sans demander explicitement un « tri ». Sert aussi à modifier les
  règles de tri (« ignore les clashs de moins de 10 mm », « le lot CVC s'appelle GCV chez nous »), et à comparer les
  clashs aux réservations déjà percées dans Revit, avec un plugin Revit qui liste les trous
  des murs et des dalles, à détecter les clashs directement dans Revit, sans Navisworks,
  et à les afficher dans Revit, avec un repère à chaque endroit, pour corriger les réseaux.
compatibility: Python 3.11 ou plus, avec openpyxl et python-docx
---

# Tri des clashs

Un rapport de clash contient souvent des centaines de clashs pour quelques dizaines de vrais sujets. Ce skill fait le
tri répétitif pour que la personne garde son temps pour les arbitrages. Le calcul est fait par un script, toujours de la
même façon ; ton rôle est de préparer les entrées, de lire le résultat avec un œil critique et de l'expliquer.

Écris en français simple, avec le vocabulaire de la synthèse (lot, réservation, voile, indice).

## Déroulé

1. **Trouve les fichiers.** Il faut le rapport XML. S'il n'y en a pas, ou s'il n'est pas lisible, explique l'export avec
   `references/export-navisworks.md`. Si l'export prend trop de temps, propose le plugin Revit de `references/clashs-revit.md`. Demande aussi le `suivi-clash.xlsx` de la fois précédente s'il existe : il porte
   les numéros, les décisions et les commentaires. Un ancien rapport XML marche aussi, mais sans les commentaires.
2. **Prends les règles du projet.** `regles.toml`, dans ce skill, contient les règles par défaut. Pour un projet,
   copie-le en `regles-projet.toml` à côté du suivi et modifie seulement la copie : un réglage d'un chantier ne doit pas
   s'appliquer à un autre. Redemande cette copie la fois suivante, avec le suivi.
3. **Lance le script** dans un dossier de sortie neuf, daté. Utilise des chemins complets, car le script est dans le
   dossier du skill et les fichiers sont ailleurs :

   ```bash
   python <dossier du skill>/scripts/tri_clash.py <...>/rapport.xml --precedent <...>/ancien/suivi-clash.xlsx \
       --regles <...>/regles-projet.toml --sortie <...>/2026-01-12
   ```

   Un rapport du plugin Revit (`clashs-<niveau>-<date>.xml`) se donne pareil : lis alors `references/clashs-revit.md`. Il contient déjà
   les trous. Sinon, si la personne a la liste des trous de Revit, ajoute `--trous <...>/trous-<maquette>.json`.
   Il affiche les sujets, ce qui est sorti de la liste et les points à vérifier : pas besoin de relire l'Excel.
4. **Traite les lignes « À vérifier ».** Un lot non reconnu ou un élément de nature inconnue fausse le tri. Propose
   l'ajout qui manque dans les règles, puis relance. Ne devine pas un lot : demande.
   Le lot vient du nom du fichier, y compris par un numéro de lot (`PROJET_7010_R25.rvt`) à ajouter dans `[lots]`, sinon du jeu de sélection du test (`MAQ CVC`). Le calque, lui, est le nom du niveau
   dans la maquette : il ne dit rien du lot, et un même niveau peut avoir plusieurs noms (`N01`, `R+1`), à relier dans
   `[niveaux]`. S'il reste « PLB ou ELE », ou si des groupes sont exportés sur une seule ligne et cachent des clashs,
   dis-le et propose de refaire l'export.
5. **Relis avant de présenter.** Regarde quelques sujets de chaque tri, et tous les motifs « À ignorer » : un vrai conflit
   écarté coûte bien plus cher sur le chantier qu'un faux clash relu pour rien.
6. **Présente l'essentiel** : nombre de clashs et de sujets, les sujets à arbitrer les plus lourds avec leur numéro, ce
   qui est nouveau, ce qui a nettement bougé (« Clashs avant »), et ce que tu trouves douteux. Donne les deux fichiers.
7. **Pour corriger les réseaux**, propose le bouton « Afficher les clashs » du plugin Revit : `references/afficher-revit.md`. Il relit
   `suivi-clash.xlsx`, « Tri validé » compris.

## Ce que tu ne décides pas

Quel lot se déplace, si une poutre peut être percée, si une réservation est acceptable : ce sont des décisions de
synthèse et de bureau d'études. Tu peux donner les éléments utiles, pas trancher. Le compte rendu reste un projet tant
que la personne ne l'a pas relu ; ne l'envoie à personne.

Les rapports contiennent des données de projet. Ne les ajoute pas à un dépôt Git et ne les envoie pas ailleurs.

## Lire le résultat

- **Sujet** : entre deux réseaux, un sujet est un endroit : le même chemin de câbles qui touche deux gaines à 10 m d'écart
  donne deux sujets. Un réseau qui touche 12 poutres est un seul arbitrage. Un réseau qui traverse 3 murs donne 3 réservations.
  Une gaine, son coude et son calorifuge au même endroit de la même poutre forment un seul sujet. Un voile et son
  doublage traversés au même endroit donnent une seule réservation.
- **Contact ou traversée** : un réseau à peine enfoncé dans un mur ou une dalle part « À arbitrer ». Il frôle la paroi,
  s'arrête dedans, ou passe dans un trou trop petit ou décalé. C'est une déduction d'après l'enfoncement. Dis-le.
  Avec le plugin Revit, c'est mesuré : colonne « Traverse » du Détail.
- **Réservations déjà percées** : demande si elles le sont, et dans quel indice de la maquette structure. Un réseau qui
  passe bien dans son trou ne donne aucun clash. Une « Réservation » veut donc dire trou manquant, ou trou absent de la
  version chargée. Propose le plugin Revit « Lister les trous » (`references/trous-revit.md`) : il relève tous les trous
  de la maquette structure, et la colonne « Trou dans Revit » dit alors s'il en existe un à l'endroit du clash. Il distingue aussi une réservation
  posée mais pas percée : la demande existe déjà, c'est la structure qu'il faut relancer. Sans lui,
  fais comparer un mur dans Revit et dans Navisworks avant de diffuser la liste.
- **Volumes de pièces** : les pièces Revit sont des volumes, pas des objets. Leurs clashs sont ignorés et restent au Détail.
  S'il y en a beaucoup et presque aucun avec une cloison ou un plafond, demande si le jeu architecture contient bien ces
  éléments : un test sur un jeu incomplet rassure à tort.
- **Même ID, plusieurs exemplaires** : des prises ou luminaires partagent parfois un ID dans le rapport. Le suivi les
  distingue par leur position. Donne le repère et les coordonnées, car l'ID ne suffit pas à les trouver.
- **À ignorer** : regroupé sur une ligne par motif, lots et niveau. Tout reste visible dans l'onglet Détail.
- **États dans la liste** : Nouveau, Toujours là, Reclassé (même conflit, autre tri proposé), Revenu (il était sorti).
- **États de sortie** : Résolu (Navisworks le confirme), Absent du rapport, Fusionné dans un autre sujet, Non recontrôlé
  (son test n'est pas dans le rapport ou n'avait aucun objet d'un côté, son endroit n'est pas dans la zone choisie dans Revit, ou seules les copies de son lot ont été contrôlées). Ne présente pas un sujet absent comme résolu : il peut manquer à cause d'un
  filtre à l'export, par exemple si les clashs approuvés ne sont pas inclus.
- **Numéros** : un sujet garde le sien, même s'il sort puis revient.
- **Cases jaunes** : à remplir par la personne, et reprises la fois suivante. « Tri validé » l'emporte sur « Tri proposé ».
  Un « À ignorer » validé est annulé, avec une alerte, si le sujet gagne un clash ou s'enfonce de plus de 10 mm.
- **ID côté 1 / côté 2** : à coller dans Revit, commande « Sélectionner par ID », dans la maquette du lot concerné.

**Un lot qui noie les autres** (souvent l'architecture) se met à part avec `a_part` : `references/clashs-revit.md` donne la méthode.

## Modifier les règles

Quand la personne corrige un tri, demande-toi si c'est un cas isolé (colonne « Tri validé ») ou une habitude (nouvelle
règle). Pour une règle, redis-la en une phrase, ajoute-la dans la copie du projet au bon rang, car la première qui
correspond s'applique, puis relance avec le même suivi précédent : les sujets « Reclassé » montrent l'effet. Les champs
sont expliqués en tête du fichier.

**Par défaut, aucun contact n'est accepté** : seul un enfoncement de moins de 1 mm est ignoré.

**Le piège du seuil.** « Chez nous on ignore sous 40 mm » est la demande la plus courante, et la plus risquée. Pour un
réseau qui traverse un mur ou une dalle, l'enfoncement vaut à peu près son diamètre : un tube DN32 donne 32 mm et il lui
faut quand même un trou. Ajoute donc une règle à l'emplacement prévu dans le fichier, après les traversées, au lieu
d'augmenter le seuil de la première règle. Dis à la personne que tu as gardé les traversées en réservation, et vérifie
qu'elle parlait bien d'enfoncement et non de diamètre.

## Essayer sans données réelles

`exemple/semaine-1.xml` et `exemple/semaine-2.xml` sont deux rapports fictifs qui se suivent.
Après une modification du script, lance `python -m pytest tests`. `tests/exemple-clashs-revit.xml` est un rapport fictif du plugin Revit.
Pour modifier le plugin, vois `references/trous-revit.md`.
