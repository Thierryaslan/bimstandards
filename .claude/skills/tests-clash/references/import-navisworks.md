# Importer les tests dans Navisworks Manage

Seule la version **Manage** a le Clash Detective. Les noms de menus peuvent varier un peu selon la version et la langue.

## Avant

1. Enregistre une copie du fichier NWF ou NWD et travaille dessus pour le premier essai.
2. Ouvre la fenêtre **Jeux** et vérifie que chaque jeu attendu existe, avec exactement le même nom et dans le même
   dossier. Clique dessus : des éléments doivent être sélectionnés.

## Import

1. Ouvre le **Clash Detective**.
2. Clique sur le bouton **Importer/Exporter les tests de clash**, puis **Importer les tests de clash**.
3. Choisis `tests-navisworks.xml`.

## Vérifier

1. Le nombre de tests affichés est celui annoncé par l'outil.
2. Sur deux ou trois tests, ouvre l'onglet **Sélectionner** : le bon jeu est choisi à gauche et à droite.
3. Clique sur **Tout mettre à jour**.
4. Un test à 0 clash est suspect tant que tu n'as pas vérifié que ses deux jeux contiennent des éléments.

## Si aucun jeu n'est choisi d'un côté

Le nom ou le dossier du jeu ne correspond pas. Navisworks importe quand même le test, sans message. Corrige le chemin dans
`tests-projet.toml`, supprime les tests vides dans Navisworks, puis réimporte.

## Si un test affiche peu ou pas de clashs

Clique sur chacun de ses deux jeux dans la fenêtre Jeux et regarde ce qui est sélectionné. Pour l'architecture, vérifie que
les cloisons, les plafonds et les portes en font partie, et pas seulement les façades. Les **pièces** Revit n'ont rien à y
faire : ce sont des volumes, que chaque réseau traverse. tri-clash les ignore, mais elles gonflent le nombre de clashs.

S'il manque des éléments ou des trous dans Navisworks alors qu'ils sont dans Revit :

- un `.nwd` est une photo : il ne suit pas les maquettes. Repars du `.nwf`, ou recharge le bon indice ;
- à l'ouverture d'un `.rvt`, Navisworks peut ne lire que ce qu'une vue 3D affiche. L'option est dans les lecteurs de
  fichiers, page Revit. D'après l'aide d'Autodesk, il cherche une vue 3D dont le nom contient « Navis », sinon il prend la
  première. Fais préparer par chaque lot une vue « Navisworks » sans rien de masqué ni zone de coupe.

## Si un jeu manque

Un jeu de recherche se met à jour tout seul quand une maquette change d'indice ; un jeu de sélection simple garde une liste
figée. Dans la liste, un jeu de recherche porte des jumelles, un jeu de sélection simple un rond bleu. Un jeu figé peut
se vider quand le nom d'une maquette change, par exemple avec une date, et il ne s'exporte pas en XML : seuls ses dossiers
le sont. Préfère donc un jeu de recherche par lot :

1. **Rechercher des éléments**, avec une condition sur le nom du fichier du lot, par exemple « contient » `_CVC_`.
2. Lance la recherche et vérifie la sélection.
3. Enregistre-la dans la fenêtre **Jeux** avec le nom utilisé dans la matrice, par exemple `MAQ CVC`.

Pour les projets suivants, la fenêtre Jeux permet d'exporter les jeux de recherche en XML et de les réimporter.
