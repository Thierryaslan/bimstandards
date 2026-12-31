# Audit de maquette : conception

Projet à valider. Rien n'est encore construit. Ce dépôt est public : aucune donnée d'affaire ici.

## Pourquoi

- Un BIM manager externe audite nos maquettes. Lire son rapport, retrouver les éléments, répartir et répondre prend du temps.
- On veut trouver les défauts avant lui, pour recevoir moins de remarques.
- On veut contrôler de la même façon les maquettes reçues des CET, avant de les utiliser en synthèse.

## Les trois usages

| | 1. Répondre à un audit | 2. Auditer avant envoi | 3. Auditer un CET |
|---|---|---|---|
| Départ | Rapport du BIM manager (PDF, Excel, Word) | Notre maquette | La maquette du CET |
| Résultat | Suivi Excel et réponses à relire | Liste des écarts à corriger chez nous | Un rapport par entreprise, et des notes internes à part |
| Contenu | Toutes ses remarques, avec ses numéros | Tous les écarts, même mineurs | Seulement ce que la convention BIM exige du CET |
| Tour suivant | Remarque corrigée, toujours là, ou revenue | Idem | Idem, par entreprise |

## Déroulé d'un audit (usages 2 et 3)

1. **Relever.** Un script de lecture passe par le pont pyRevit et écrit l'état de la maquette dans un fichier. Un seul envoi,
   donc un seul clic « Oui » dans Revit. Sans Revit, on lit un export IFC, avec moins de contrôles.
2. **Contrôler.** Un script compare le relevé aux règles de l'affaire. Mêmes données, même résultat.
3. **Relire.** L'agent `auditeur-maquette` part du relevé et des règles, sans connaître la conversation. Il écarte les faux
   écarts en disant pourquoi, contrôle ce qui demande du jugement et rédige. Plusieurs maquettes : un agent par maquette.
4. **Présenter.** Écarts classés bloquant, à corriger ou mineur, avec les ID à coller dans Revit.

## Premiers contrôles

| Contrôle | Pont Revit | IFC |
|---|---|---|
| Nom du fichier | oui | oui |
| Point de base et coordonnées, par rapport à la maquette de référence | oui | en partie |
| Niveaux : noms et altitudes, par rapport à la maquette de référence | oui | oui |
| Files, par rapport à la maquette de référence | oui | si exportées |
| Nommage des familles et des types | oui | oui |
| Paramètres obligatoires vides ou hors liste | oui | s'ils sont exportés |
| Éléments sans niveau ou sans système | oui | oui |
| Sous-projets, liens, imports DWG, familles in situ | oui | non |
| Avertissements, vues, gabarits, feuilles | oui | non |

La liste définitive viendra de la convention BIM et des remarques reçues.

## Règles

- Un fichier de règles par affaire, rangé dans le dossier de travail de l'affaire, jamais dans ce dépôt.
- Une remarque du BIM manager qui se vérifie par le calcul est proposée comme nouvelle règle. L'utilisateur accepte ou non.
- Chaque écart cite sa règle. Un contrôle non fait est écrit « non contrôlé », jamais « conforme ».
- Une réponse « corrigé » n'est proposée qu'après un nouveau relevé qui le confirme.
- Un numéro ne change jamais d'un tour à l'autre.

## Ce que l'outil ne fait pas

- Corriger, enregistrer ou synchroniser la maquette.
- Envoyer une réponse ou un rapport : tout reste un projet à relire.
- Décider qu'un écart est acceptable, ou qui doit corriger en cas de doute.
- Refaire les clashs (`tri-clash`) ou la compilation des réservations.

## Approches envisagées

1. **Skill, scripts et agent relecteur, par le pont pyRevit (proposée).** Rien à installer en plus, résultat stable, regard neuf de
   l'agent. Il faut Revit ouvert sur le PC.
2. **Agent seul.** Plus rapide à écrire, mais deux audits de la même maquette pourraient donner deux listes différentes : gênant
   pour suivre des numéros et pour l'opposer à une entreprise.
3. **Nouveau bouton dans le plugin Revit C#.** Utilisable sans Claude, mais plus long à faire, à compiler par version de Revit et à
   réinstaller à chaque nouveau contrôle.

## Ordre de réalisation

1. Répondre à un audit : aucun accès à Revit nécessaire. Il faut un vrai rapport reçu.
2. Auditer avant envoi : il faut la convention BIM, et un essai sur le PC avec Revit ouvert.
3. Auditer un CET : mêmes contrôles, avec le rapport par entreprise.

## Choix faits sans avoir été demandés

- Suivi en Excel et rapport en Word, comme `tri-clash`. Le PDF à la charte reste possible avec le skill existant.
- Trois gravités : bloquant, à corriger, mineur. À remplacer par celles du BIM manager si son rapport en a.
- Skill et agent distribués ensemble, comme `tri-clash`, pour servir hors de ce dépôt.
