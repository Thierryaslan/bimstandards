# Conception du skill `cheminement-clash`

31/12/2026. À relire et à valider avant tout développement.
Ce dépôt est public : aucun nom d'entreprise, d'affaire ou de client ici, ni dans le code, ni dans les exemples.

## 1. En bref

Quand un réseau est en clash, Claude propose jusqu'à trois tracés de remplacement, contrôlés en 3D contre tous les lots. La personne
qui fait la synthèse choisit. Claude copie alors le réseau depuis le lien, au même emplacement, dans le sous-projet `SYN_<lot>` de la
maquette de synthèse, et applique le tracé. Quand le lot envoie un nouvel indice, Claude dit s'il a repris la solution, puis
propose de supprimer la copie.

**Pourquoi.** Aujourd'hui, tout se fait à la main : chercher un passage, copier depuis le lien, coller, modifier, puis revérifier
chaque copie à chaque indice. L'outil fait la recherche et la vérification. Les décisions restent à la personne.

## 2. À l'usage

**« Propose des solutions pour le sujet 12. »** Le numéro vient du suivi de tri-clash. On peut aussi donner deux ID et leurs maquettes.
Réponse (exemple inventé) :

> **Sujet 12 : gaine CVC 500 x 300 contre poutre 30 x 60**, file 3-B, R+1
>
> | | Solution | Clashs restants | Jeu mini | Hauteur libre | À savoir |
> |---|---|---|---|---|---|
> | **A** | Passer dessous, -350 mm sur 2,40 m | Aucun | 50 mm | 2,45 m | 4 coudes à 45° |
> | **B** | Décaler de 800 mm vers la file 4 | Aucun | 60 mm | 2,80 m | Traverse une cloison : réservation 600 x 400 à demander |
>
> Par le dessus : impossible, dalle à 120 mm. Contrôlé contre STR, ARC, PLB, ELE. **SPK non chargé, donc non contrôlé.**
> **Conseil : A**, sauf si le plafond doit rester au-dessus de 2,50 m.

Un sujet peut toucher plusieurs tronçons. Chacun a alors ses propres solutions : « 12.1 A », « 12.2 A ».

Une image 3D par solution montre le réseau actuel, l'obstacle et le nouveau tracé, en trois couleurs.

**« Essaie par la droite », « descends plutôt de 400 ».** Le calcul est refait avec cette contrainte.

**« Applique la A du sujet 12. »** Claude redit en une phrase ce qu'il va écrire, attend l'accord, puis donne la liste de ce qui a été créé.

**« Retire la solution du sujet 12. »** Il supprime ce qu'il a créé pour ce sujet, et rien d'autre.

**« Le lot CVC est passé à l'indice D, contrôle mes copies. »** Voir la partie 7.

## 3. Périmètre

**Première version**
- Déplace les gaines rectangulaires et rondes et les tuyaux, sur des tronçons droits et horizontaux.
- Contrôle contre tous les lots chargés, y compris les copies `SYN_` déjà faites, à la main ou par l'outil.

**Plus tard, dans cet ordre** : chemins de câbles, tronçons verticaux, changement de section (500 x 300 en 750 x 200),
pose de l'objet de réservation.

**Annoncé « à étudier à la main », avec la raison** : réseau en pente, piquage dans la zone à dévier, clash sur un té, un coude,
un accessoire ou un équipement, tronçon trop court, réseau flexible, élément de fabrication. Dans un sujet à plusieurs tronçons,
seul le tronçon concerné part à la main.

**Hors sujet** : pertes de charge et dimensionnement, plans et fiches PDF, envoi de quoi que ce soit aux lots.

**À ne jamais faire**
- Annoncer « aucun clash » quand un lot n'est pas chargé, ou qu'un objet n'a pas pu être lu, sans le dire.
- Donner une cote qui ne vient pas du moteur de calcul. Claude n'estime rien en 3D.
- Percer une poutre, un poteau ou une fondation : c'est seulement cité comme une piste, avec « avis du BE structure obligatoire ».
- Présenter une réservation comme acquise. Un voile ou une dalle se traverse avec une demande, que la structure valide ou refuse.
- Écrire ou supprimer dans la maquette sans accord. Synchroniser, même sur demande : c'est la personne qui le fait.

## 4. Les règles du projet

Un fichier `regles-cheminement.toml`, copié par projet comme `regles-projet.toml` de tri-clash. Il réutilise les noms de lots de tri-clash.
**Toutes ces valeurs sont des propositions de départ, à corriger par la personne qui fait la synthèse.**

| Réglage | Départ | Sens |
|---|---|---|
| `ordre` | tuyaux sous pression, chemins de câbles, gaines | Ce qui bouge en premier entre deux réseaux |
| `fixes` | STR, CM, ARC | Lots qui ne bougent jamais |
| `gravitaires` | EU, EV, EP, condensats | Mots du type de système qui désignent un réseau en pente, en plus de la pente lue |
| `jeu_mm` | 50 | Distance voulue entre le réseau, isolant compris, et le reste. Peut être précisé par paire de lots |
| `jeu_reservation_mm` | 50 | Jeu de chaque côté du réseau, isolant compris, pour la taille de la réservation à demander |
| `hauteur_libre_min_m` | vide | Vide : la hauteur est affichée, sans être jugée |
| `deport_max_mm` | 1000 | Décalage le plus grand essayé |
| `pas_mm` | 50 | Pas de recherche |
| `droit_mini_mm` | 100 | Longueur droite à garder entre deux coudes et aux extrémités |
| `angles` | 45, puis 90 | Coudes essayés, dans cet ordre |
| `reprise_mm` | 50 | Au nouvel indice, écart accepté pour dire « repris » |

## 5. Comment une solution est trouvée

1. **Du sujet aux éléments.** L'onglet Détail du suivi donne, pour chaque clash, le fichier, l'ID et la position. La maquette est
   cherchée par son nom exact, puis par un nom proche, car elle a pu changer d'indice. Dans les deux cas, elle n'est retenue que si l'ID y existe
   et passe à l'endroit du clash. Sinon, ou s'il en reste deux, on demande. (`Memoire.MemeMaquette` ne suffit pas : elle ne compare que les quatre
   premiers morceaux du nom et peut confondre deux lots.)
2. **Le tronçon.** L'élément en clash, plus les éléments droits de même section alignés avec lui bout à bout, jusqu'au prochain coude, té ou
   équipement. Si le clash porte sur l'isolant, c'est son tuyau ou sa gaine qui compte. **Les deux extrémités du tronçon ne bougent
   jamais**, car le reste du réseau est dans le lien.
3. **Qui bouge.** Contre un lot fixe : le réseau. Entre deux réseaux : le premier dans `ordre`, puis l'autre si le premier n'a pas de
   solution. Si le premier est d'un genre pas encore géré (chemin de câbles), on le dit, puis on essaie l'autre.
4. **Les tracés essayés.** Dessous, dessus, et des deux côtés. Un seul décalage couvre tous les obstacles du sujet sur ce tronçon, pour ne pas
   monter et descendre à chaque poutre. On part du plus petit décalage qui dégage l'obstacle avec le jeu, puis on
   augmente par pas jusqu'au premier tracé sans clash, ou jusqu'au maximum.
5. **Le contrôle.** Le tracé est construit en volume, coudes et isolant compris, puis comparé à tout ce qui se trouve autour avec
   `Collision.Comparer`, le calcul déjà utilisé par « Détecter les clashs ».
   - Sans le jeu, un contact est un **clash**. Avec le jeu, c'est un **jeu insuffisant** : signalé, pas éliminé.
   - Une poutre, un poteau ou une fondation traversés sont toujours un clash : le tracé est refusé.
   - Un voile, une dalle ou une cloison peuvent être traversés. C'est une **réservation à demander**, avec sa taille et sa position. La
     structure dira si elle est validée.
   - S'il y a déjà un trou ou une réservation à cet endroit : assez grand et pas refusé, on le réutilise. Trop petit, on demande de
     l'agrandir. **Refusé, le tracé n'est pas proposé.** Le plugin lit déjà ces cases sur les objets de réservation.
   - Ne comptent pas : le tronçon lui-même, sa propre copie `SYN_`, ce qui est raccordé à ses extrémités, les originaux déjà remplacés
     par une copie, et ce que la détection ignore déjà (pièces, objets démolis, objets de réservation).
6. **Le classement.** Sans clash d'abord, puis sans nouvelle réservation, jeu respecté, hauteur libre suffisante si elle est réglée, moins de coudes,
   décalage le plus petit. On garde trois solutions au plus, de directions différentes.
7. **Si rien ne passe.** On dit ce qui bloque dans chaque direction. Si le seul blocage est un réseau plus facile à déplacer, on montre
   la solution avec « impose de déplacer aussi… ».

**Reconnaître les copies `SYN_` et leurs originaux.** C'est nécessaire dès les propositions, car il y a déjà des copies faites à la main.
Les éléments `SYN_` raccordés entre eux forment un groupe. Ses extrémités libres sont cherchées dans le lien du même lot, à 10 mm près.
Tout ce que le lien contient entre ces deux points est remplacé par la copie, même si la section a changé ou si des morceaux ont été
supprimés. Si une extrémité n'est pas retrouvée, l'outil montre la copie et demande ce qu'elle remplace.

**Hauteur libre** : du dessous du réseau, isolant compris, jusqu'au sol de l'architecte s'il est chargé, sinon jusqu'à la dalle brute. La réponse dit lequel.

**Gauche et droite** ne veulent rien dire en plan : on écrit « vers la file 4 », ou à défaut une direction en degrés.

## 6. Appliquer un tracé

**Avant d'écrire, tout est contrôlé.** Au moindre écart, on s'arrête sans rien écrire :
- la maquette de synthèse est la bonne, en travail partagé, sans transaction ouverte ;
- le tronçon n'a pas changé depuis la proposition, et le tracé, recalculé, est toujours bon ;
- le sous-projet `SYN_<lot>` existe. Sinon, on demande avant de le créer ;
- un niveau de la synthèse correspond à celui du tronçon, par le nom ou par l'altitude à 10 mm près ;
- les types et les familles de coudes existent dans la synthèse. Sinon, on les nomme et la personne décide : elle colle elle-même un premier
  élément, ou elle accepte l'import, fait alors à part.

**Écriture, en une seule transaction :**
1. Copier le tronçon et son isolant depuis le lien, avec la position du lien. Vérifier que la copie est au même endroit, à 1 mm près.
2. Mettre les copies dans `SYN_<lot>`.
3. Couper le tronçon aux deux points calculés, retirer le milieu, créer les nouveaux morceaux avec le même type, la même section, le même
   système et le même isolant, puis poser les coudes.
4. Marquer chaque élément créé d'une fiche invisible (stockage extensible de Revit) : sujet, solution, maquette et indice d'origine,
   `UniqueId` de l'original, extrémités et section d'origine, date.
5. Vérifier : extrémités inchangées, tout est raccordé, tout est dans le bon sous-projet, aucun niveau ni famille créé.

**Si la copie crée un niveau ou perd le système du réseau**, le tronçon est recréé avec les types et le niveau de la synthèse, au lieu d'être
copié. Le résultat est le même dans `SYN_<lot>`. L'étape 1 dira laquelle des deux façons marche.

**Après**, les vraies formes sont recontrôlées contre tous les lots, car un vrai coude peut être plus grand que prévu. S'il reste un clash, on le
dit et on propose de retirer ou d'essayer une variante.

**Annulation.** Annuler une transaction qui a importé une famille a déjà fait planter Revit. C'est pour ça que les familles sont contrôlées
avant. Si une famille arrive quand même, on n'annule pas : on supprime les éléments créés par leur ID, on valide et on le signale. L'effet
de Ctrl+Z après coup est à tester, il n'est pas promis.

**Réservations.** Le tracé s'applique sans attendre l'avis de la structure, car la demande se fait à partir de lui. La fiche de la copie
retient les réservations dont elle dépend.

**Si le tronçon a déjà une copie `SYN_`**, le tracé repart de l'original et remplace la copie, après accord.

## 7. Au nouvel indice du lot

Pour chaque copie des sous-projets `SYN_` du lot, le moteur compare la maquette rechargée au tracé de la copie :

| Constat | Comment on le voit | Proposition |
|---|---|---|
| **Repris** | Le réseau du lot suit la copie, à `reprise_mm` près, avec la même section | Supprimer la copie |
| **Autre solution, qui marche** | Le réseau a changé, et il n'a plus de clash à cet endroit | Supprimer la copie |
| **Autre solution, avec un clash** | Le réseau a changé, et il touche encore quelque chose | Montrer le clash, la personne décide |
| **Rien de changé** | L'original est toujours là, à 10 mm près | Garder la copie, relancer le lot |
| **Disparu** | Plus rien à cet endroit | La personne décide |

Claude présente toute la liste, attend l'accord, puis supprime par ID. Un élément emprunté par un collègue arrête la suppression. La liste de ce
qui a été supprimé est gardée dans un fichier.

**Au retour de la structure**, le même contrôle signale les copies dont une réservation est refusée, et Claude propose un autre tracé.

**Copies faites à la main**, sans fiche : l'original est retrouvé comme dans la partie 5. S'il ne l'est plus, c'est que le lot a changé son
réseau : le tracé de la copie suffit alors pour dire s'il l'a repris.

## 8. Ce qui change dans « Détecter les clashs » et tri-clash

Aujourd'hui, la maquette ouverte compte comme un seul lot, et les originaux corrigés ressortent toujours en clash.

- Les objets d'un sous-projet `SYN_<lot>` sont rangés dans ce lot. `SYN_CVC` est donc comparé à PLB, à STR et à `SYN_PLB`.
- Un clash sur un original remplacé reste dans le rapport, avec une marque. tri-clash le met dans un nouvel état, **« Corrigé en
  synthèse »**, hors de la liste à arbitrer. Il ne doit pas disparaître : le lot doit encore reprendre la correction.
  Un sujet prend cet état quand tous ses clashs portent sur des originaux remplacés.
- Le reste du comportement ne change pas quand il n'y a aucun sous-projet `SYN_`.

## 9. Construction

### Approches étudiées

| Approche | Pour | Contre |
|---|---|---|
| **1. Skill, moteur C# et pont pyRevit existant (choisie)** | Calcul de clash déjà comparé à Navisworks ; compilé pour Revit 2023, 2024 et 2025 ; testable sans Revit | Chargement du moteur par le pont à prouver |
| 2. Skill avec des scripts seulement | Rien de compilé à distribuer | Calcul de clash à réécrire et à revalider, sans doute plus lent |
| 3. Nouveau serveur MCP | Standard | Le pont existe déjà et fait ce travail |

### Le pont

Une extension pyRevit déjà installée sur les postes. Elle reçoit un script Python (IronPython 2.7) sur le poste lui-même, à l'adresse
`127.0.0.1`, avec un jeton, et l'exécute dans Revit après un « Oui » de la personne. Donc :
- **Claude doit tourner sur le PC où Revit est ouvert.** Une session dans le cloud ne peut pas utiliser ce skill.
- L'adresse, le port et l'emplacement du jeton se règlent sur le poste. Ils ne sont pas écrits dans ce dépôt.
- Les postes n'ont souvent que le Python de pyRevit, sans `openpyxl`. Le suivi Excel est donc lu avec la bibliothèque standard.

### Les pièces

| Pièce | Où | Rôle | Dépend de |
|---|---|---|---|
| `Cheminement.cs` | `plugin-revit/` | Géométrie pure : tronçon + obstacles + règles → solutions | `Geometrie.cs`, `Maillage.cs`. Rien de Revit |
| `Reseau.cs` | `plugin-revit/` | Lire un tronçon et ses obstacles dans les liens | Revit, `Detection.cs` |
| `Copies.cs` | `plugin-revit/` | Reconnaître les copies `SYN_`, lire et écrire leur fiche, contrôler un nouvel indice | Revit |
| `Appliquer.cs` | `plugin-revit/` | Copier, couper, raccorder, retirer | Revit, `Copies.cs` |
| `Pont.cs` | `plugin-revit/` | Quatre entrées : `Proposer`, `Appliquer`, `Controler`, `Supprimer`. Chacune lit un fichier JSON et en écrit un | Les précédentes |
| `cheminement-clash/` | `skills/` | `SKILL.md`, règles, client du pont, lecture du suivi Excel, moteur compilé pour chaque version de Revit | Le pont installé sur le poste |

- **Les scripts envoyés par le pont restent très courts** : charger le moteur, appeler une entrée. Toute la logique est dans le moteur.
- **Un envoi par action.** Chaque envoi demande un « Oui » dans Revit : plusieurs sujets se traitent en un seul envoi, images comprises.
- **Le résultat fait foi dans le fichier écrit**, pas dans la réponse du pont. Après un délai dépassé, on ne renvoie jamais sans avoir relu.
- **Images** : vue 3D et volumes provisoires, export, puis tout est annulé. Aucune famille n'est importée dans cette opération.
- **Fichiers de travail** : un dossier local par maquette et par jour, hors dépôt. Les motifs sont à ajouter au `.gitignore`.
- **Le client du pont est écrit pour ce skill.** Le code interne d'une entreprise n'est pas recopié dans ce dépôt public.

## 10. Étapes et essais

Chaque étape est livrée et essayée avant la suivante, sur une **copie détachée** de la maquette de synthèse.

| Étape | Contenu | Réussie si |
|---|---|---|
| **1. Essai du pont** | Charger le moteur, lire les liens, produire une image provisoire. Puis, dans une maquette jetable, copier un tronçon depuis un lien | Le nombre de liens est juste, l'image est lisible et ne laisse rien. On sait ce que deviennent niveau, système et isolant |
| **2. Proposer** | Parties 4, 5 et 8 | Sur 10 sujets du périmètre déjà réglés à la main, au moins 7 ont une solution jugée acceptable. On compte aussi la part des sujets réels qui partent « à la main » |
| **3. Appliquer** | Partie 6 | 10 tracés appliqués : extrémités en place, tout raccordé, aucun plantage, retrait complet possible. Aucun « aucun clash » démenti par Navisworks |
| **4. Nouvel indice** | Partie 7 | Sur un vrai changement d'indice, chaque constat est le même que celui fait à la main |

**Sans Revit**, à chaque changement : `Cheminement.cs` est essayé sur des cas construits (poutre, deux poutres, dalle trop proche,
tronçon trop court, piquage, réseau parallèle), le reste sur la fausse maquette de `essais/`, et tri-clash avec `pytest`.

**Si l'étape 1 échoue**, le moteur est installé comme le plugin actuel, et le pont appelle le plugin déjà chargé. Le reste ne change pas.

## 11. Points à vérifier dans Revit

Vus dans la documentation de l'API 2023 et 2025, pas encore essayés :
- le chargement d'un moteur .NET par le pont, **dans Revit 2023 d'abord**. Attention, `ElementId.Value` et `ElementId(Int64)` n'existent
  pas en 2023 : un script qui les utilise s'y arrête. Le moteur passe par `Lecture.Numero`, qui gère les deux cas ;
- le moteur porte un autre nom que le plugin installé (`MoteurCheminement`, pas `SyntheseTrous`), sinon Revit pourrait garder l'ancien ;
- l'import d'un skill qui contient un `.dll` : un skill avec un `.zip` a déjà été refusé ;
- la copie d'un tronçon isolé depuis un lien : ce que deviennent son système, son isolant et son niveau ;
- les coudes choisis par Revit : bon type et bonne taille.

## 12. Décisions

**Décidé le 31/12/2026**
1. Un tracé peut traverser un voile ou une dalle pas encore percés. La demande de réservation suit, et la structure la valide ou non.
2. Revit 2023 est essayé en premier. Les versions 2024 et 2025 restent compilées.

**Choix faits sans demander, à corriger si besoin**

1. Les valeurs de départ de la partie 4.
2. L'état « Corrigé en synthèse » dans tri-clash.
3. L'original masqué ou non dans le lien : l'outil n'y touche pas.
4. Le suivi Excel n'est pas modifié. Claude donne la phrase à mettre dans la colonne Commentaire.
5. Au nouvel indice, une solution différente mais sans clash suffit pour proposer la suppression.

## 13. Laissé à la personne qui développe

La forme exacte des fichiers JSON, le découpage en volumes des coudes, les couleurs et le cadrage des images, l'optimisation de la recherche,
le texte des messages.
