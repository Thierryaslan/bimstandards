# Relever les trous dans Revit

Le bouton pyRevit **Lister les trous** lit la maquette structure et écrit la liste de ses trous. tri-clash dit ensuite, pour
chaque clash avec un mur ou une dalle, si un trou existe à cet endroit. Il ne modifie rien dans Revit.

Il est écrit pour Revit 2023, 2024 et 2025. Il a été essayé sur les moteurs de pyRevit avec une fausse maquette, et ses
fonctions existent dans les trois versions. Au premier usage chez quelqu'un, fais donc faire l'essai ci-dessous.

## Installer

1. Il faut [pyRevit](https://github.com/pyrevitlabs/pyRevit/releases), dans une version qui prend en charge le Revit utilisé.
   Sur un poste d'entreprise, le service informatique doit parfois l'autoriser.
2. Ferme Revit. Dans l'Explorateur Windows, ouvre `%APPDATA%\pyRevit\Extensions` (crée `Extensions` s'il n'existe pas).
3. Copie dedans le dossier `Synthese.extension`, qui est dans `pyrevit/` de ce skill. Attention au double dossier créé en
   décompressant : `Extensions\Synthese.extension\Synthese.tab` doit exister.
4. Ouvre Revit : l'onglet **Synthese** contient le bouton **Lister les trous**.

Si l'onglet manque : pyRevit > Settings > Custom Extension Directories (Répertoires d'extension personnalisés), ajoute le
dossier `Extensions`, puis enregistre et recharge.

## Essayer sur un seul mur

Ouvre la maquette structure elle-même, pas celle où elle est en lien. Sélectionne un mur dont tu connais les trous et clique
sur le bouton : il affiche leur forme, leurs dimensions et leur hauteur au-dessus du niveau, sans créer de fichier.

## Créer la liste

1. Ne sélectionne rien, clique sur le bouton et choisis où enregistrer.
2. Il écrit `trous-<maquette>.json`, à donner avec le rapport de clash, et le même contenu en `.csv` pour Excel.
3. Refais-la à chaque nouvel indice de la structure.

Ces fichiers contiennent des données de projet : ne les publie pas.

## Lire la comparaison

| Trou dans Revit | Ce que ça veut dire |
|---|---|
| Aucun trou | Rien à moins de 50 cm : réservation à demander, ou réseau à déplacer |
| Trop petit ou décalé | Le clash est au bord d'un trou |
| Trou à côté | Un trou à moins de 50 cm : décalé, ou prévu pour un autre réseau |
| Au bord de la paroi | Près du bord du mur ou d'une ouverture qui le touche (porte, passage en tête de voile) : à regarder |
| Trou présent | Le trou existe dans Revit : la maquette chargée dans Navisworks est sans doute plus ancienne |
| Non contrôlé | Paroi courbe, illisible, ou absente de la liste |

La comparaison part du point de clash, pas du contour du réseau : le rapport ne donne pas ses dimensions. Elle oriente la
vérification, sans la remplacer. Le tri ne change pas : c'est une colonne de plus dans le suivi.

Le script trouve seul si Navisworks utilise les coordonnées partagées ou celles du projet. Les poutres, les poteaux et les murs
de l'architecture ne sont pas lus, sauf en lançant aussi le bouton dans la maquette ARC : `--trous` accepte plusieurs fichiers.
