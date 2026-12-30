# Relever les trous dans Revit

Le plugin Revit **Lister les trous** lit la maquette structure et écrit la liste de ses trous. tri-clash dit ensuite, pour
chaque clash avec un mur ou une dalle, si un trou existe à cet endroit. Il lit aussi les **objets de réservation** (familles dont
le nom contient « réservation », « RSV » ou « percement ») et dit s'ils percent vraiment la paroi. Il ne modifie rien dans Revit : sa commande est
déclarée en lecture seule.

Le plugin prêt à installer est `plugin-synthese-revit.zip`, pour Revit 2023, 2024 et 2025. Il contient quatre boutons :
**Lister les trous**, décrit ici, **Détecter les clashs** (`clashs-revit.md`), dont le rapport contient déjà les trous, **Afficher les clashs**
et **Retirer les repères** (`afficher-revit.md`). Il n'est pas dans ce skill, car
Claude refuse d'importer un skill qui contient un zip. Il est dans le dépôt GitHub `bimstandards`, dossier `.claude/plugin-revit/`. Si
tu n'y as pas accès, demande le fichier à la personne : elle l'a peut-être déjà installé. La lecture des trous et
des objets de réservation a tourné sur une vraie maquette dans Revit 2023, pas encore dans 2024 et 2025. Au premier usage chez
quelqu'un, fais faire l'essai sur un mur, ci-dessous.

Les cases « validée » ou « refusée » ne veulent quelque chose que si l'équipe s'en sert. Vides partout, même sur les réservations
percées, elles ne disent pas qu'une demande attend une réponse.

## Installer

1. Avant de décompresser : clic droit sur le zip > **Propriétés** > coche **Débloquer** si la case est là. Sinon, Windows
   peut empêcher Revit de charger le plugin.
2. Ferme Revit et décompresse. Il y a un dossier par version : `2023`, `2024`, `2025`.
3. Dans l'Explorateur, ouvre `%APPDATA%\Autodesk\Revit\Addins\2024` (ou l'autre année). Copie dedans le **contenu** du dossier
   de la même année : le fichier `SyntheseTrous.addin` et le dossier `SyntheseTrous`, côte à côte.
4. Ouvre Revit. Il signale un plugin non signé : choisis de toujours le charger. L'onglet **Synthèse**, ou celui choisi ci-dessous, contient
   les boutons.

Pour remplacer une version plus ancienne, ferme Revit et écrase les deux éléments. S'il y a un `onglet.txt` à garder, copie-le avant.

« Assemblage introuvable » au démarrage : le dossier `SyntheseTrous` n'est pas à côté du `.addin`. Si l'onglet manque : vérifie l'année du dossier, que le `.addin` n'est pas dans un sous-dossier, et que le `.dll` est débloqué
(clic droit > Propriétés). Sur un poste d'entreprise, le service informatique doit parfois l'autoriser. Pour le désinstaller,
supprime ces deux éléments.

## Choisir l'onglet

Le nom de l'onglet est dans `SyntheseTrous\onglet.txt`, à côté du `.dll`. La personne y écrit celui de ses autres plugins,
exactement comme dans le ruban, puis redémarre Revit. Si un nouvel onglet apparaît, le nom est mal recopié. Si elle donne le nom,
mets-le toi-même dans les trois `onglet.txt` du zip avant de l'envoyer.

## Essayer sur un seul mur

Ouvre la maquette structure elle-même, pas celle où elle est en lien. Sélectionne un mur dont tu connais les trous et clique
sur le bouton : il affiche leur forme, leurs dimensions et leur hauteur au-dessus du niveau, sans créer de fichier.

## Créer la liste

1. Ne sélectionne rien, clique sur le bouton et choisis où enregistrer.
2. Revit peut sembler figé pendant la lecture d'une grosse maquette. Le plugin écrit `trous-<maquette>.json`, à donner avec le rapport de clash, et le même contenu en `.csv` pour Excel.
3. Refais-la à chaque nouvel indice de la structure.

Ces fichiers contiennent des données de projet : ne les publie pas.

## Lire la comparaison

| Trou dans Revit | Ce que ça veut dire |
|---|---|
| Aucun trou | Ni trou ni réservation posée à moins de 50 cm : réservation à demander, ou réseau à déplacer |
| Réservation refusée ou supprimée | Un objet est posé là, mais sa case « refusée » ou « supprimée » est cochée : réseau à déplacer, ou à rediscuter |
| Réservation posée, pas percée | La demande existe déjà, le mur n'est pas encore percé : relancer la structure, ne pas redemander |
| Trop petit ou décalé | Le clash est au bord d'un trou |
| Trou à côté | Un trou à moins de 50 cm : décalé, ou prévu pour un autre réseau |
| Au bord de la paroi | Près du bord du mur ou d'une ouverture qui le touche (porte, passage en tête de voile) : à regarder |
| Trou présent | Le trou existe dans Revit : la maquette chargée dans Navisworks est sans doute plus ancienne |
| Non contrôlé | Paroi courbe, illisible, ou absente de la liste |

La comparaison part du point de clash, pas du contour du réseau : le rapport ne donne pas ses dimensions. Elle oriente la
vérification, sans la remplacer. Le tri ne change pas : c'est une colonne de plus dans le suivi.

Le script trouve seul si Navisworks utilise les coordonnées partagées ou celles du projet. Les poutres, les poteaux et les murs
de l'architecture ne sont pas lus, sauf en lançant aussi le plugin dans la maquette ARC : `--trous` accepte plusieurs fichiers.

## Modifier le plugin

Le code C# est dans le dépôt GitHub `bimstandards`, dossier `.claude/plugin-revit/`. Il faut le SDK .NET 8 de Microsoft.
Seul `Marques.cs` écrit dans la maquette : garde les autres en lecture seule. Après un changement :

1. `dotnet run -c Release` dans `essais-collision/` : vérifie le calcul des conflits sur des formes connues. Puis `dotnet run` dans
   `essais/` : fait tourner le reste sur une fausse maquette, sans Revit. Avec un quatrième argument, il relit un vrai `suivi-clash.xlsx`.
   Les fenêtres et les repères ne s'essaient que dans Revit.
2. Refais les trois exemples de `tests/` (commande en tête de `tests/test_plugin.py`), puis lance `python -m pytest tests`.
3. `emballer.sh` : compile les trois versions et remplace le zip.
