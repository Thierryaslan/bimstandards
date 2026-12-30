# Détecter les clashs directement dans Revit

Le plugin **Détecter les clashs** compare les maquettes en lien dans la maquette de synthèse Revit et écrit un rapport que tri-clash
lit comme celui de Navisworks. Plus d'export NWC ni de rapport à refaire à la main. Il ne modifie rien : sa commande est déclarée en
lecture seule. Il est dans le même zip que « Lister les trous » : l'installation et le choix de l'onglet sont dans `trous-revit.md`.

**Il a été comparé à Navisworks sur un vrai projet**, sur un niveau et tous les lots : 288 des 307 clashs de Navisworks retrouvés, sans
compter les volumes de pièces. Contre la structure seule, pour un lot réseau : 117 sur 119. Les maquettes avaient changé d'indice entre
les deux, donc on ne sait pas si les 19 restants sont corrigés ou ratés. La charpente et l'architecture n'ont donné que 18 clashs à comparer.

Pour comparer les deux, ne te fie pas aux seuls ID : Navisworks donne souvent celui d'un morceau imbriqué (coude, linteau d'une
fenêtre), le plugin celui de l'élément. Compare aussi la position. Regarde également si les deux couvrent le même volume : le
plugin lit les planchers du bas et du haut du niveau, qu'une maquette Navisworks découpée par zone peut ne pas contenir.

## Lancer

1. Ouvre la **maquette de synthèse**. Recharge les liens (Gérer > Gérer les liens). Si les réseaux y sont copiés au lieu d'être en lien,
   la fenêtre permet de séparer leurs lots : vois `afficher-revit.md`, aussi quand seuls quelques réseaux sont copiés.
2. Clique sur **Détecter les clashs**. Coche les réseaux à contrôler, puis les maquettes avec lesquelles les comparer. Écris le nom
   court de chaque lot. Les choix sont retenus, même quand une maquette change d'indice.
3. Choisis le niveau bas et le niveau haut. Pour aller plus vite, ouvre avant une vue 3D avec une zone de coupe, et coche la case.
4. Revit est occupé pendant le calcul. Une fenêtre montre l'avancement et permet d'annuler.
5. Le fichier `clashs-<niveau>-<date>.xml` se donne à tri-clash avec le dernier suivi. Il contient aussi les trous et les réservations
   des parois touchées : pas besoin de `--trous`.
6. Pour voir les clashs triés dans Revit et corriger les réseaux : `afficher-revit.md`.

Garde les noms de lots des tests Navisworks (`CVC`, `STR`...) : le test « CVC vs STR » porte alors le même nom, et le suivi continue.

## Comparer avec Navisworks

À faire une fois par projet, avec les **mêmes indices** des deux côtés. Donne le rapport du plugin et le suivi fait avec Navisworks :

- **Toujours là** : les deux trouvent le conflit.
- **Nouveau** : seul le plugin le trouve. Normal si le jeu de sélection Navisworks était incomplet. Sinon, à vérifier dans la maquette.
- **Absent du rapport** : seul Navisworks le trouvait. À vérifier en premier, car le plugin a pu le rater.
- **Non recontrôlé** : hors du niveau, de la zone de coupe ou des lots choisis. Ne dit rien.

## Quand l'architecture donne des milliers de clashs

L'architecte redessine souvent les objets des autres lots : le luminaire de l'électricien, le voile de la structure, la gaine technique.
Dans l'ordre :

1. **Mets-la à part** : `a_part = ["ARC"]` dans `[reglages]`. Ses sujets vont dans leur propre onglet, et le compte rendu reste lisible.
2. **Dis ce que sont ses murs** : Revit les range tous dans « Murs ». Dans `[types]`, donne le début des noms de ses cloisons.
3. **Écarte les doublons**, avec les règles d'exemple de `regles.toml` (`lot = "ARC"`, `meme_categorie = true`). Avant d'écarter son
   béton, vérifie paroi par paroi que la structure en a une au même endroit, et garde les autres avec leur ID dans `sauf_mots`.
4. **Annonce chaque motif écarté** avec son nombre de clashs, et demande confirmation. Un doublon mal repéré cache un vrai conflit.

## Ce que le rapport dit en plus

| Dans l'onglet Détail | Sens |
|---|---|
| Traverse : oui | Le réseau traverse toute l'épaisseur du mur ou de la dalle : réservation |
| Traverse : en partie | Une partie de sa section seulement touche : trou trop petit ou décalé, ou réseau qui longe la paroi |
| Traverse : le long | Il est couché dans l'épaisseur sur plus d'un mètre : tuyau noyé dans une dalle, par exemple. Ce n'est pas une réservation |
| Traverse : non | Il entre et s'arrête dedans, ou touche la surface |
| Section du réseau, Axe | Taille du morceau de réseau en conflit et position de son axe : de quoi préremplir une demande de réservation |

La section est celle de l'objet touché, **sans jeu**, et sans l'isolant s'il est modélisé à part : l'isolant a sa propre ligne.
Les dimensions de la réservation restent à fixer par le lot.

## Limites

- Les objets sans volume dans Revit ne sont pas contrôlés : ils sont comptés dans les points à vérifier.
- Ignorés : pièces, espaces, objets démolis, variantes secondaires, volume de lumière des luminaires. Les objets de réservation sont lus à part.
- Une famille peut contenir un autre volume qui n'est pas de la matière (zone de dégagement, débattement de porte). Si un appareil
  cause des dizaines de clashs à lui seul, une alerte le dit : `taille_m` et `sous_categories`, dans le XML, aident à comprendre.
- Un lien non chargé n'est pas contrôlé. La fenêtre le dit en rouge.
- Deux objets d'une maquette en lien ne sont pas comparés entre eux. Dans la maquette ouverte, ils le sont s'ils sont de deux lots différents.
- Seulement les contacts réels, à partir de 1 mm : pas de test de distance minimale entre deux objets.
- Le croisement de files le plus proche ne tient compte que des files droites.
