# Plan de l'étape 1 : l'essai du pont

> **Pour l'agent qui développe :** SOUS-SKILL REQUIS : superpowers:subagent-driven-development ou superpowers:executing-plans, tâche par
> tâche. Les étapes ont une case (`- [ ]`) pour le suivi.

**But :** prouver, dans Revit 2023, que Claude peut faire tourner le moteur de calcul par le pont, produire une image sans rien laisser
dans la maquette, et savoir ce que devient un tronçon copié depuis un lien.

**Architecture :** un petit moteur C# (`MoteurCheminement.dll`), compilé avec les fichiers du plugin actuel, a trois entrées qui rendent du
JSON. Un client Python lui envoie un script très court par le pont, et lit le résultat dans un fichier. Un skill guide l'essai.

**Outils :** C# 12, .NET Framework 4.8 (Revit 2023 et 2024) et .NET 8 (Revit 2025), Python 3.11 ou plus sans bibliothèque ajoutée, IronPython 2.7 côté pont.

**Conception :** `2026-12-31-cheminement-clash.md`. Les étapes 2 à 4 auront chacune leur plan, écrit après le résultat de celle-ci : c'est lui qui
dira s'il faut copier ou recréer un tronçon.

## Contraintes générales

- Dépôt public : aucun nom d'entreprise, d'affaire ou de client. L'adresse du pont et l'emplacement du jeton ne sont pas écrits dans le dépôt.
- Revit 2023 d'abord. 2024 et 2025 doivent compiler. Jamais `ElementId.Value` ni `IntegerValue` directement : `Lecture.Numero`.
- Script envoyé par le pont : 100 % ASCII, Python 2.7. Toute la logique est dans le moteur.
- Jamais de synchronisation ni d'enregistrement. Jamais d'essai « copier puis annuler ». Jamais de renvoi après un délai dépassé.
- Textes en français simple, avec les accents. Le plugin installé ne change pas de comportement.
- Zéro avertissement de compilation (`TreatWarningsAsErrors`).

## Points de vigilance

1. **Le plugin `SyntheseTrous` est déjà chargé dans Revit** : le moteur doit être le nouveau, pas l'ancien. (Tâches 1 et 4)
2. **Le nom d'utilisateur Windows a un accent ou un espace** : le script reste en ASCII et trouve ses fichiers. (Tâche 4)
3. **Le pont ne répond pas à temps** : le client ne renvoie rien et dit où lire le résultat. (Tâche 4)
4. **La maquette ouverte n'est pas la synthèse**, ou ses liens sont déchargés : un message clair, pas une erreur technique. (Tâches 1 et 2)
5. **L'essai de copie est lancé dans la vraie maquette** : refus, sans rien écrire. (Tâche 3)

## Fichiers

| Fichier | Rôle |
|---|---|
| `plugin-revit/moteur/moteur.csproj` | Compile `MoteurCheminement.dll` |
| `plugin-revit/moteur/Json.cs` | Écrit un objet simple en JSON |
| `plugin-revit/moteur/Pont.cs` | Les trois entrées : `Etat`, `Image`, `Copier` |
| `plugin-revit/moteur/Troncon.cs` | Choisit un tronçon d'essai dans les liens |
| `plugin-revit/moteur/VueProvisoire.cs` | Image 3D, puis annulation |
| `plugin-revit/moteur/CopieEssai.cs` | Copie depuis un lien, et compte rendu |
| `plugin-revit/essais/` | Essais sans Revit, complétés |
| `skills/cheminement-clash/SKILL.md`, `references/essai-pont.md` | Guide de l'essai |
| `skills/cheminement-clash/scripts/pont.py`, `tests/test_pont.py` | Client du pont et ses tests |
| `skills/cheminement-clash/moteur/<année>/MoteurCheminement.dll` | Moteur compilé |

Tous les chemins partent de `.claude/`.

---

### Tâche 1 : le moteur et l'état de la maquette

**Fichiers :** créer `moteur/moteur.csproj`, `Json.cs`, `Pont.cs`. Modifier `SyntheseTrous.csproj` (exclure `moteur/**` de `Compile`),
`essais/essais.csproj` (ajouter `../moteur/Json.cs;../moteur/Pont.cs`), `essais/FauxRevit.cs`, `essais/Essais.cs`.

**Interfaces**
- Utilise : `Detection.Maquettes(Document)`, `Memoire.DevinerLot(string)`, `Lecture.Numero(ElementId)`.
- Produit : `static string Json.De(object? valeur)` ; `static string Pont.Etat(Document doc)` ; `const string Pont.Version = "0.1.0"`.

- [ ] **1. Écrire les essais** dans `Essais.cs`. Ajouter à `FauxRevit.cs` seulement ce qu'ils demandent : `Document.IsWorkshared`, `IsDetached`,
  `IsModifiable`, `Element.WorksetId`, `Workset`, `WorksetKind.UserWorkset`, `FilteredWorksetCollector`.

```csharp
Verifier("json", Json.De(new Dictionary<string, object?> { ["a"] = "é\"\\", ["b"] = 1.5, ["c"] = true, ["d"] = null, ["e"] = new object[] { 1, "x" } }),
         "{\"a\":\"é\\\"\\\\\",\"b\":1.5,\"c\":true,\"d\":null,\"e\":[1,\"x\"]}");
// synthese : 2 liens chargés, 1 déchargé, un sous-projet SYN_CVC avec 2 éléments
var etat = System.Text.Json.JsonDocument.Parse(Pont.Etat(synthese)).RootElement;
Verifier("état : liens", string.Join(", ", etat.GetProperty("liens").EnumerateArray().Select(l => $"{l.GetProperty("lot")} {l.GetProperty("charge")}")), "CVC True, STR True,  False");
Verifier("état : copies", etat.GetProperty("sous_projets_syn")[0].GetProperty("nom").GetString() + etat.GetProperty("sous_projets_syn")[0].GetProperty("elements"), "SYN_CVC2");
Verifier("état : sans lien", Pont.Etat(new Document { Title = "SEUL" }).Contains("\"conseil\":\"Ouvre la maquette de synthèse, celle où les lots sont en lien.\""), true);
```

- [ ] **2. Lancer `dotnet run` dans `essais/`.** Attendu : échec de compilation, `Pont` et `Json` inconnus.
- [ ] **3. Écrire le code.** `Etat` rend : `moteur`, `revit`, `maquette`, `partagee`, `detachee`, `transaction_ouverte`, `liens` (`nom`, `lot`, `charge`,
  `reseaux` = nombre de gaines, tuyaux et chemins de câbles), `sous_projets_syn` (`nom`, `elements`), `conseil` (texte ou `null`). Un sous-projet compte si
  son nom commence par `SYN_`. `moteur.csproj` reprend les réglages de `SyntheseTrous.csproj` (cible, `Api`, `REVIT$(Revit)`), avec
  `<AssemblyName>MoteurCheminement</AssemblyName>`, `<Version>0.1.0</Version>`, et compile `../Geometrie.cs;../Maillage.cs;../Lecture.cs;../Reservations.cs;../Fichier.cs;../Detection.cs;../Rapport.cs` et ses propres fichiers.
- [ ] **4. Relancer les essais.** Attendu : tout `ok`. Puis `dotnet build moteur/moteur.csproj -c Release -p:Revit=2023`, 2024 et 2025, et
  `dotnet build SyntheseTrous.csproj -c Release -p:Revit=2023`. Attendu : 0 avertissement, 0 erreur, et le fichier s'appelle `MoteurCheminement.dll`.
- [ ] **5. Commit** : « Ajoute le moteur de cheminement et son état de la maquette ».

### Tâche 2 : l'image provisoire

**Fichiers :** créer `moteur/Troncon.cs`, `moteur/VueProvisoire.cs`. Modifier `Pont.cs`, `essais/` (avec `../moteur/Troncon.cs`).

**Interfaces**
- Utilise : `Maquette`, `Maquette.Placer(XYZ)`.
- Produit : `sealed class Troncon { Element Element; Maquette Maquette; P A, B; double LargeurM, HauteurM; bool Isole; }` ;
  `static Troncon? Troncon.Choisir(List<Maquette> maquettes)` ; `static string Pont.Image(Document doc, string dossier)`.

- [ ] **1. Écrire les essais** de `Choisir`, sur la fausse maquette complétée de `MEPCurve`, `LocationCurve` et des paramètres de section :
  - un tuyau de 1,5 m, un de 3 m en pente de 2 %, une gaine droite et horizontale de 3 m : c'est la gaine ;
  - deux candidats de 3 m, dont un isolé : c'est l'isolé ;
  - rien d'assez long : `null`. Les éléments de la maquette ouverte ne comptent jamais, seulement ceux des liens.
- [ ] **2. Lancer.** Attendu : échec, `Troncon` inconnu.
- [ ] **3. Écrire `Choisir`.** Gaine ou tuyau, droit, au moins 2 m, écart de hauteur entre les bouts de 1 mm au plus. Section lue dans les paramètres
  largeur et hauteur, ou diamètre.
- [ ] **4. Relancer.** Attendu : `ok`.
- [ ] **5. Écrire `Pont.Image`.** Dans un `TransactionGroup` : une vue 3D isométrique avec une zone de coupe à 1 m autour du tronçon, le tracé d'essai
  (décalé de 500 mm vers le bas au milieu) en `DirectShape` vert, export en PNG de 2000 pixels, puis **`RollBack` dans un `finally`**.
  Rend `image`, `lien`, `element`, `reste` (différence du nombre d'éléments avant et après), `transaction_ouverte`. Sans tronçon : `conseil` = « Aucun
  tronçon droit d'au moins 2 m dans les liens chargés. » S'arrête avant d'écrire si `doc.IsModifiable` est déjà vrai.
- [ ] **6. Compiler les trois versions.** Attendu : 0 avertissement. Cette partie ne se vérifie que dans Revit.
- [ ] **7. Commit** : « Montre un tracé d'essai sans rien laisser dans la maquette ».

### Tâche 3 : la copie d'essai

**Fichiers :** créer `moteur/CopieEssai.cs`. Modifier `Pont.cs`, `essais/`.

**Interfaces**
- Utilise : `Troncon.Choisir`.
- Produit : `static string? CopieEssai.Refus(Document doc)` ; `static string Pont.Copier(Document doc)`.

- [ ] **1. Écrire les essais de `Refus`** :

```csharp
Verifier("copie refusée dans la vraie maquette", CopieEssai.Refus(new Document { Title = "PRJ_SYN", IsWorkshared = true }),
         "Essai refusé : le nom de la maquette doit contenir ESSAI. Rien n'a été modifié.");
Verifier("copie refusée sans sous-projets", CopieEssai.Refus(new Document { Title = "PRJ_SYN_ESSAI" }),
         "Essai refusé : la maquette n'a pas de sous-projets. Garde-les en l'ouvrant détachée. Rien n'a été modifié.");
Verifier("copie acceptée", CopieEssai.Refus(new Document { Title = "PRJ_SYN_ESSAI", IsWorkshared = true }), null);
```

- [ ] **2. Lancer.** Attendu : échec, `CopieEssai` inconnu.
- [ ] **3. Écrire `Refus` et `Copier`.** `Copier` appelle `Refus` avant toute chose. Puis, en une transaction **validée** : `CopyElements` du tronçon et de
  son isolant avec `GetTotalTransform()` et les types de destination, sous-projet `SYN_ESSAI` créé s'il manque. Rend `crees` (`id`, `categorie`, `type`,
  `niveau`, `systeme`, `sous_projet`), `ecart_mm` (extrémité la plus éloignée de l'original), `isolant_copie`, `niveaux_crees`, `familles_creees`,
  `types_crees`, `avertissements`. Un avertissement de Revit est noté et passé, pas affiché.
- [ ] **4. Relancer les essais et compiler les trois versions.** Attendu : `ok`, 0 avertissement.
- [ ] **5. Commit** : « Essaie la copie d'un tronçon depuis un lien ».

### Tâche 4 : le client du pont

**Fichiers :** créer `skills/cheminement-clash/scripts/pont.py`, `skills/cheminement-clash/tests/test_pont.py`.

**Interfaces**
- Utilise : `Pont.Etat(doc)`, `Pont.Image(doc, dossier)`, `Pont.Copier(doc)` de `MoteurCheminement.dll`, type `SyntheseTrous.Pont`.
- Produit : `lire_poste(chemin: Path) -> dict` ; `installer_moteur(source: Path, annee: str, cible: Path) -> Path` ;
  `script(moteur: Path, entree: str, sortie: Path, *args: str) -> str` ; `envoyer(code: str, description: str, poste: dict, delai: float) -> None` ;
  commande `pont.py etat|image|copier [--sec] [--dossier D]`.

`poste.json`, dans `~/.claude/cheminement-clash/`, est écrit sur chaque PC : `url`, `revit` (`"2023"`), `jeton_fichier` et `jeton_fonction` (le fichier Python du
pont et sa fonction qui rend les en-têtes). Le script envoyé charge le moteur sans passer par le plugin déjà installé :

```python
import io, System, traceback
from System.Reflection import Assembly
try:
    m = Assembly.LoadFile(MOTEUR).GetType("SyntheseTrous.Pont").GetMethod(ENTREE)
    r = m.Invoke(None, System.Array[System.Object]([doc] + ARGS))
    f = io.open(SORTIE, "w", encoding="utf-8"); f.write(r); f.close()
except Exception:
    f = io.open(SORTIE + ".erreur.txt", "w", encoding="utf-8"); f.write(unicode(traceback.format_exc(), "utf-8", "replace")); f.close()
```

- [ ] **1. Écrire les tests**, avec un petit serveur HTTP local pour `envoyer` :

```python
def test_script_en_ascii_meme_avec_des_accents(tmp_path):
    s = script(Path("C:/Users/Hélène B/moteur.dll"), "Image", Path("C:/Users/Hélène B/r.json"), "C:/Été")
    s.encode("ascii"); ast.parse(s)
    assert "\\xe9" in s and "é" not in s

def test_poste_absent_explique_quoi_faire(tmp_path):
    with pytest.raises(SystemExit, match="poste.json"):
        lire_poste(tmp_path / "poste.json")

def test_moteur_copie_par_version_et_annee(tmp_path): ...      # <cible>/0.1.0/2023/MoteurCheminement.dll, pas recopié s'il existe déjà
def test_annee_sans_moteur(tmp_path): ...                      # SystemExit qui cite l'année demandée et celles disponibles
def test_le_jeton_et_le_code_sont_envoyes(serveur, poste): ... # en-têtes de jeton_fonction, corps {"code", "description"}
def test_delai_depasse_ne_renvoie_rien(serveur_lent, poste): ...  # une seule requête reçue, message « Ne relance pas » avec le chemin du résultat
def test_pont_eteint(poste): ...                               # message « Le pont ne répond pas », sans trace Python
def test_erreur_du_moteur_affichee(tmp_path): ...              # le contenu de .erreur.txt est montré, code de sortie 1
```

- [ ] **2. Lancer `python -m pytest skills/cheminement-clash/tests`.** Attendu : échec, `pont` introuvable.
- [ ] **3. Écrire `pont.py`.** Bibliothèque standard seulement. Délai de 600 s. Chaque appel écrit dans un nouveau fichier `<entree>-<date>-<heure>.json` du
  dossier de travail (`~/Documents/cheminement-clash` par défaut). `--sec` écrit le script sans l'envoyer. Le résultat est lu dans le fichier, jamais dans la réponse.
- [ ] **4. Relancer.** Attendu : tout passe. Lancer aussi les tests de `tri-clash` et de `tests-clash` : inchangés.
- [ ] **5. Commit** : « Ajoute le client du pont ».

### Tâche 5 : le skill d'essai et la livraison

**Fichiers :** créer `skills/cheminement-clash/SKILL.md`, `references/essai-pont.md`. Modifier `plugin-revit/emballer.sh`, `.gitignore`.

- [ ] **1. Compléter `emballer.sh`** : il compile aussi le moteur pour 2023, 2024 et 2025 dans `skills/cheminement-clash/moteur/<année>/`.
- [ ] **2. Ajouter au `.gitignore`** : `poste.json`, `etat-*.json`, `image-*.json`, `copier-*.json`, `essai-image*.png`, `moteur/**/bin/`, `moteur/**/obj/`.
- [ ] **3. Écrire `SKILL.md`.** Il dit clairement que la version 0.1 ne propose pas encore de tracé. Il guide Claude : trouver le pont sur le poste et écrire `poste.json`
  avec l'accord de la personne, puis les trois essais dans l'ordre, un « Oui » dans Revit à chaque fois.
- [ ] **4. Écrire `essai-pont.md`**, la marche à suivre et le tableau à remplir :

| Essai | Où | Réussi si |
|---|---|---|
| `etat` | Maquette de synthèse, en lecture | Même nombre de liens que dans Gérer les liens, lots justes |
| `image` | Maquette de synthèse | Image lisible, `reste` = 0, et rien à annuler dans Revit |
| `copier` | **Copie détachée**, sous-projets gardés, enregistrée avec `ESSAI` dans son nom | `ecart_mm` ≤ 1, `niveaux_crees` et `familles_creees` vides, système et isolant présents |

  À la fin, fermer la copie d'essai sans l'enregistrer. Faire les essais **avec le plugin actuel installé**, pour vérifier que les deux vivent ensemble.
- [ ] **5. Vérifier l'ensemble** : `emballer.sh`, les deux essais C#, les trois suites `pytest`, et `git grep` sans nom d'entreprise ni d'affaire.
- [ ] **6. Commit** : « Ajoute le skill cheminement-clash, version d'essai ».

---

## Après l'essai

Le résultat est noté dans la partie 11 de la conception. Il décide de trois choses avant le plan de l'étape 2 :
- le moteur est embarqué dans le skill, ou installé comme le plugin ;
- un tronçon se copie, ou se recrée ;
- les images viennent de Revit, ou d'un dessin fait à part.
