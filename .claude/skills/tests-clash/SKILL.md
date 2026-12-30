---
name: tests-clash
description: "Prépare les tests de clash d'un projet BIM pour Navisworks Manage : à partir d'une matrice lot contre lot réutilisable, fabrique le fichier XML à importer dans le Clash Detective et une matrice Excel. À utiliser dès que la personne veut créer, préparer, standardiser ou réutiliser des tests de clash, parle de matrice de clash, de tests types, de tolérances ou de priorités entre lots, démarre la synthèse d'un nouveau projet, ajoute un lot, ou dépose un XML de tests exporté de Navisworks pour en reprendre les réglages. Pour trier les résultats d'un rapport de clash, utiliser tri-clash."
---

# Tests de clash types

Recréer les mêmes tests à chaque projet prend du temps et donne des rapports faits chaque fois autrement. Ce skill part
d'une matrice commune et fabrique les tests du projet. Un test par paire de lots : on sait toujours quels lots sont en
conflit, et tri-clash n'a plus rien à deviner.

Écris en français simple, avec le vocabulaire de la synthèse.

## Déroulé

1. **Trouve les noms exacts des jeux.** Un test désigne ses éléments par le nom d'un jeu de Navisworks, au caractère près.
   Si la personne a un XML de Navisworks (rapport de clash ou export de tests), lis-le :

   ```bash
   python <dossier du skill>/scripts/generer_tests.py --lire <...>/export.xml
   ```

   Sinon, demande une capture de l'onglet **Sélectionner** du Clash Detective, avec les dossiers ouverts : elle montre les
   noms **et** les dossiers, qui comptent autant. N'invente ni un jeu ni son dossier : Navisworks importe sans rien dire un test dont
   le jeu est introuvable, avec une sélection vide. Il affiche alors 0 clash, qui se lit comme « tout va bien ».
2. **Fais la copie du projet.** Copie `tests-types.toml` en `tests-projet.toml` à côté des fichiers du projet, et modifie
   seulement la copie : `dossier`, `[jeux]`, puis les familles si besoin. Laisse vide un jeu que tu ne connais pas : ses
   tests passent « en attente » et restent visibles dans la matrice.
3. **Lance le script** avec des chemins complets :

   ```bash
   python <dossier du skill>/scripts/generer_tests.py --config <...>/tests-projet.toml --sortie <...>/dossier
   ```

   Si des tests de la matrice sont déjà dans Navisworks, ajoute `--lots STR ARC` pour ne sortir que les tests de ces
   lots : réimporter les autres risque de les mettre en double.
4. **Donne les fichiers** : `tests-navisworks.xml` à importer, `matrice-tests.xlsx` à relire, et `tests-projet.toml` à
   garder pour la suite. Explique l'import avec `references/import-navisworks.md`.
5. **Fais vérifier l'import** avant de se fier aux résultats : nombre de tests, et présence d'éléments des deux côtés de
   chaque test. Si quelque chose bloque, demande le message exact et un export des tests fait par leur Navisworks, puis
   compare les deux fichiers.

## Ce que tu proposes, et ce que la personne décide

Les priorités, les tolérances et les lots à croiser sont des choix de synthèse. La matrice fournie est une proposition :
dis-le, et change-la quand la personne la corrige. Une habitude valable partout va dans `tests-types.toml` ; un réglage
de chantier reste dans la copie du projet.

La tolérance par défaut est de 1 mm. Une tolérance plus grande cache des clashs avant même le rapport, alors qu'un tri
dans tri-clash les garde visibles. Propose donc plutôt une règle de tri quand quelqu'un veut « moins de bruit ».

## Avec tri-clash

- tri-clash reconnaît un clash au nom du test et aux deux éléments. Garde les mêmes noms de tests pendant tout le projet.
- Pour remplacer un ancien test par ceux de la matrice, supprime l'ancien dans Navisworks et fais un rapport **avant**
  les corrections suivantes : tri-clash retrouve alors les sujets par leurs éléments et garde les numéros. Si l'ancien
  test reste à côté des nouveaux, les mêmes clashs sont comptés deux fois.
- Exporte ensuite tous les tests dans un seul rapport.

Les noms de jeux, de dossiers et de fichiers sont des données de projet : ne les ajoute pas à un dépôt Git public.

## Limites connues

- Les tests durs ont été importés et lancés avec succès dans Navisworks Manage. Les types « jeu » et « doublons » n'ont pas
  encore été confirmés par un export réel : fais-les vérifier en premier si tu les actives.
- Le fichier ne crée pas les jeux : ils doivent déjà exister dans Navisworks.

Après une modification du script, lance `python -m pytest tests`.
