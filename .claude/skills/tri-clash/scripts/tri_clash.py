#!/usr/bin/env python3
"""Regroupe, trie et compare les clashs d'un rapport XML de Navisworks (Clash Detective) ou du plugin Revit.

Exemple :
    python tri_clash.py rapport.xml --precedent suivi-clash.xlsx --trous trous-PRJ_STR.json --sortie dossier/

Produit dans le dossier de sortie :
    suivi-clash.xlsx         le tableau de suivi (à redonner la fois suivante avec --precedent)
    compte-rendu-clash.docx  le compte rendu par lot (projet, à relire)

Lit seulement le rapport : ne touche ni aux maquettes, ni au fichier Navisworks.
"""
import argparse
import datetime as dt
import json
import math
import re
import sys
import tomllib
import unicodedata
import xml.etree.ElementTree as ET
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from pathlib import Path

ARBITRER, RESERVATION, IGNORER = "À arbitrer", "Réservation", "À ignorer"
TRIS = (ARBITRER, RESERVATION, IGNORER)
NOUVEAU, REVENU, RECLASSE, PERSISTANT = "Nouveau", "Revenu", "Reclassé", "Toujours là"
ETATS = (NOUVEAU, REVENU, RECLASSE, PERSISTANT)
# Navisworks confirme / le clash n'est plus dans le rapport / son test n'est plus dans le rapport / absorbé par un autre
RESOLU, ABSENT, NON_CONTROLE, FUSIONNE = "Résolu", "Absent du rapport", "Non recontrôlé", "Fusionné"
LOT_INCONNU = "À préciser"
REGLES_PAR_DEFAUT = Path(__file__).resolve().parent.parent / "regles.toml"

METRES = {"m": 1.0, "cm": 0.01, "mm": 0.001, "ft": 0.3048, "in": 0.0254, "km": 1000.0, "yd": 0.9144}
RESEAUX = {"gaine", "canalisation", "cable", "calorifuge", "equipement", "reseau"}  # reseau : nature exacte inconnue
FAMILLES = RESEAUX | {"porteur", "paroi", "cloison", "plafond", "second_oeuvre", "piece", "autre"}
# Le même appareil peut porter un seul ID pour tous ses exemplaires : au-delà de cette distance, ce n'est pas le même.
PORTEE_RECOPIE_M = 0.3  # un réseau recopié sans changement donne le même point de clash ; un peu de marge s'il a été ajusté
PORTEE_EXEMPLAIRE_M = 2
# Une maquette Revit liée apparaît sous la forme « PRJ_CVC.rvt : 53 : emplacement <Non partagé> ».
FICHIER = re.compile(r"^(.*\.(?:nwc|nwd|nwf|rvt|ifc|dwg|dgn))(?: : .*)?$", re.IGNORECASE)
NOMS_VIDES = {"file", "fichier", "solid", "solide", "standard", "par defaut", "default", ""}

# Noms de catégories Revit (français et anglais, sans accents) -> famille
CATEGORIES = {
    "gaine": ["gaines", "gaine", "raccords de gaine", "accessoires de gaine", "gaines flexibles",
              "ducts", "duct fittings", "duct accessories", "flex ducts"],
    "canalisation": ["canalisations", "canalisation", "raccords de canalisation", "accessoires de canalisation",
                     "canalisations souples", "canalisations flexibles", "sprinklers", "pipes", "pipe fittings", "pipe accessories",
                     "flex pipes"],
    "cable": ["chemins de cables", "chemin de cables", "raccords de chemins de cables", "conduits",
              "raccords de conduits", "cable trays", "cable tray fittings", "conduit fittings"],
    "calorifuge": ["isolations des gaines", "isolation des gaines", "isolations des canalisations",
                   "isolation des canalisations", "duct insulations", "pipe insulations",
                   "duct insulation", "pipe insulation"],
    "equipement": ["installations electriques", "electrical fixtures", "dispositifs de communication",
                   "dispositifs de donnees", "dispositifs d'alarme incendie", "dispositifs d'eclairage",
                   "dispositifs de securite", "appareils de communication", "equipement de genie climatique", "bouches d'aeration", "tableaux/baies", "appareils sanitaires",
                   "equipement electrique", "luminaires", "mechanical equipment", "air terminals",
                   "plumbing fixtures", "electrical equipment", "lighting fixtures"],
    "porteur": ["ossature", "poteaux porteurs", "poteaux", "fondations", "poutres", "structural framing",
                "structural columns", "structural foundations", "connexions structurelles", "structural connections"],
    "paroi": ["murs", "sols", "toits", "walls", "floors", "roofs"],
    "plafond": ["plafonds", "faux plafonds", "ceilings"],
    "second_oeuvre": ["portes", "fenetres", "escaliers", "garde-corps", "panneaux de murs-rideaux",
                      "meneaux de murs-rideaux", "mobilier", "meubles de rangement", "doors", "windows", "stairs",
                      "railings", "curtain panels", "curtain wall mullions", "furniture", "casework"],
    "piece": ["pieces", "espaces", "rooms", "spaces"],  # volumes de calcul, pas des objets à construire
    "autre": ["modeles generiques", "equipements specialises", "generic models", "specialty equipment"],  # nature à vérifier, mais le nom Revit reste lisible
}

# Repli quand la catégorie exacte est absente (IFC, DWG...). L'ordre compte.
INDICES = [
    ("calorifuge", r"calorifuge|(duct|pipe) insulation"),
    ("cloison", r"\bcloisons?\b|\bpartitions?\b"),
    ("cable", r"chemins? de cables?|cable ?tray|ifccablecarrier"),
    ("canalisation", r"canalisation|\btubes?\b|tuyau|\bpipes?\b|ifcpipe"),
    ("porteur", r"\bpoutres?\b|\bpoteaux?\b|fondation|\bbeams?\b|\bcolumns?\b|ifcbeam|ifccolumn|ifcfooting"),
    ("paroi", r"\bmurs?\b|\bvoiles?\b|\bdalles?\b|\bplanchers?\b|\bwalls?\b|\bslabs?\b|ifcwall|ifcslab|ifcroof"),
    ("plafond", r"plafond|\bceilings?\b|ifccovering"),
    ("gaine", r"\bgaines?\b|\bducts?\b|ifcduct"),
]


def simplifier(texte):
    """Minuscules, sans accents : « Chemins de câbles » -> « chemins de cables »."""
    texte = unicodedata.normalize("NFKD", texte or "")
    return "".join(c for c in texte if not unicodedata.combining(c)).lower().strip()


def categorie(texte):
    """Forme comparable d'une catégorie Revit, sans accents ni pluriels : l'export mélange les deux."""
    return re.sub(r"(\w)s\b", r"\1", simplifier(texte))


CATEGORIE_EXACTE = {categorie(nom): fam for fam, noms in CATEGORIES.items() for nom in noms}


def contient_mot(texte, mot):
    return re.search(rf"(?<![a-z0-9]){re.escape(simplifier(mot))}(?![a-z])", simplifier(texte)) is not None


# --------------------------------------------------------------------------- données

@dataclass
class Element:
    id: str = ""
    nom: str = ""
    fichier: str = ""
    chemin: list = field(default_factory=list)
    calque: str = ""
    lot: str = LOT_INCONNU
    famille: str = "autre"
    categorie: str = ""             # catégorie Revit, sans accents
    taille: tuple | None = None     # boîte de l'objet en mètres, seulement avec le plugin Revit
    copie: str = ""                 # ID d'un réseau de la maquette ouverte dont celui-ci, en lien, est peut-être l'original

    @property
    def cle(self):
        return f"{self.lot}#{self.id}" if self.id else f"{self.lot}#{'/'.join(self.chemin)}"


@dataclass
class Clash:
    test: str
    type_test: str
    nom: str
    guid: str
    statut: str
    distance_mm: float | None
    point: tuple | None
    repere: str
    niveau: str
    groupe: str
    a: Element
    b: Element
    tri: str = ARBITRER
    raison: str = ""
    hote: "Clash | None" = field(default=None, repr=False)  # pour un isolant : le clash de sa gaine ou de son tuyau
    trou: str = ""          # ce que la maquette Revit montre à cet endroit de la paroi (voir comparer_trous)
    trou_detail: str = ""
    passage: dict | None = field(default=None, repr=False)  # seulement avec le plugin Revit : section et axe du réseau dans la paroi

    @property
    def cle(self):
        """Identité stable d'une semaine à l'autre, même si le fichier change d'indice."""
        # Sans le lot : préciser un lot dans les règles ne doit pas faire oublier le suivi.
        if self.a.id and self.b.id:
            return " | ".join([self.test, *sorted((self.a.id, self.b.id))])
        return ""


@dataclass
class Origine:
    """D'où vient le rapport. Celui du plugin Revit « Détecter les clashs » dit aussi quelle zone a été contrôlée."""
    revit: bool = False
    bas: float = -math.inf
    haut: float = math.inf
    contour: list = field(default_factory=list)  # vu de dessus ; vide si la zone n'est limitée qu'en hauteur
    trous: list = field(default_factory=list)    # listes au format de lire_trous
    maquette: str = ""                            # celle qui était ouverte
    muets: set = field(default_factory=set)       # tests dont un côté n'avait aucun objet : 0 clash n'y prouve rien
    copies_seules: set = field(default_factory=set)  # lots contrôlés seulement par leurs réseaux copiés, sans leur lien

    def contient(self, p):
        return self.bas <= p[2] <= self.haut and (not self.contour or distance_contour([p[0], p[1], 0.0], self.contour) <= 0)


@dataclass
class Sujet:
    clashs: list
    numero: str = ""
    etat: str = NOUVEAU
    suivi: dict = field(default_factory=dict)
    avant: dict = field(default_factory=dict)
    a_part: str = ""        # lot mis dans un onglet à part (réglage a_part)

    @property
    def tri(self):
        return self.clashs[0].tri

    @property
    def tri_final(self):
        valide = self.suivi.get("Tri validé")
        return valide if valide in TRIS else self.tri

    @property
    def raison(self):
        return Counter(c.raison for c in self.clashs).most_common(1)[0][0]

    @property
    def elements(self):
        """(éléments du réseau concerné, éléments en face), sans doublon, le conflit le plus profond d'abord.

        Un ordre fixe : le nom du sujet ne doit pas changer parce que Navisworks a renuméroté ses clashs."""
        ici, face = {}, {}
        for c in sorted(self.clashs, key=lambda c: (c.distance_mm or 0, sorted((c.a.cle, c.b.cle)))):
            x, y = orienter(c)
            ici.setdefault(x.cle, x)
            face.setdefault(y.cle, y)
        return list(ici.values()), list(face.values())

    @property
    def lots(self):
        ici, face = self.elements
        return list(dict.fromkeys(e.lot for e in ici + face))

    @property
    def niveaux(self):
        return list(dict.fromkeys(c.niveau for c in self.clashs if c.niveau))

    @property
    def titre(self):
        ici, face = self.elements
        def libelle(elements):
            noms = Counter(e.nom or e.famille for e in elements).most_common()
            if len(noms) == 1:
                return noms[0][0] + (f" (x{len(elements)})" if len(elements) > 1 else "")
            autres = len(elements) - noms[0][1]
            return f"{noms[0][0]} + {autres} autre{'s' if autres > 1 else ''}"
        return f"{libelle(ici)} / {libelle(face)}"

    @property
    def etat_trou(self):
        """Ce que la liste des trous de Revit dit de ce sujet : le cas le plus gênant de ses clashs."""
        return next((e for e in ETATS_TROU if any(c.trou == e for c in self.clashs)), "")

    @property
    def trou(self):
        etats = Counter(c.trou for c in self.clashs if c.trou)
        if len(etats) > 1:
            return ", ".join(f"{e} ({etats[e]})" for e in ETATS_TROU if etats[e])
        detail = next((c.trou_detail for c in self.clashs if c.trou_detail), "")
        return f"{self.etat_trou} : {detail}" if detail else self.etat_trou

    @property
    def penetration_mm(self):
        valeurs = [-c.distance_mm for c in self.clashs if c.distance_mm is not None and c.distance_mm < 0]
        return round(max(valeurs)) if valeurs else None


# --------------------------------------------------------------------------- lecture

def _texte(noeud, chemin):
    trouve = noeud.find(chemin)
    return (trouve.text or "").strip() if trouve is not None else ""


def _nombre(valeur):
    try:
        return float(str(valeur).replace(",", "."))
    except (TypeError, ValueError):
        return None


def trouver_lot(textes, lots):
    for texte in textes:
        for lot, mots in lots.items():
            for mot in mots:
                mot_s, texte_s = simplifier(mot), simplifier(texte)
                if len(mot_s) <= 4:
                    if re.search(rf"(?<![a-z0-9]){re.escape(mot_s)}(?![a-z0-9])", texte_s):
                        return lot
                elif mot_s in texte_s:
                    return lot
    return LOT_INCONNU


def trouver_famille(noeuds):
    propres = [simplifier(n) for n in noeuds]
    famille = next((CATEGORIE_EXACTE[c] for c in map(categorie, noeuds) if c in CATEGORIE_EXACTE), None)
    tout = " / ".join(propres)
    if famille == "paroi" and re.search(INDICES[1][1], tout):
        return "cloison"
    if famille:
        return famille
    return next((fam for fam, motif in INDICES if re.search(motif, tout)), "autre")


def lots_du_cote(test, cote, lots):
    """Lots possibles d'un côté du test, d'après ses jeux de sélection. Vide si l'un d'eux n'est pas reconnu."""
    noms = [n.strip().rsplit("/", 1)[-1] for loc in test.findall(f"{cote}/clashselection/locator")
            for n in (loc.text or "").split(";")]
    trouves = [trouver_lot([n], lots) for n in noms]
    return [] if LOT_INCONNU in trouves else list(dict.fromkeys(trouves))


def attribuer_lot(e, noms, regles, candidats):
    """Du plus sûr au moins sûr : fichier, côté du test, nom, famille. Sinon, dit entre quels lots on hésite.

    Le calque ne sert pas : dans une maquette Revit, c'est le nom du niveau.
    """
    lots = regles.get("lots", {})
    # Le fichier le plus précis d'abord : une maquette liée est dans un fichier hôte.
    lot = trouver_lot([m.group(1) for n in reversed(e.chemin) if (m := FICHIER.match(n))], lots)
    if lot != LOT_INCONNU:
        return lot
    if len(candidats) == 1:
        return candidats[0]
    if not candidats:
        return LOT_INCONNU
    lot = trouver_lot(noms, {k: v for k, v in lots.items() if k in candidats})
    if lot != LOT_INCONNU:
        return lot
    possibles = [c for c in candidats if c in regles.get("familles", {}).get(e.famille, [])]
    return possibles[0] if len(possibles) == 1 else " ou ".join(candidats)


def nom_revit(noeuds):
    """Nom parlant tiré du chemin catégorie / famille / type / ... / matériau. Vide si la catégorie manque."""
    rang = next((i for i, n in enumerate(noeuds) if categorie(n) in CATEGORIE_EXACTE), None)
    if rang is None or len(noeuds) < rang + 3:
        return ""
    cat, famille, type_ = noeuds[rang:rang + 3]
    nature = CATEGORIE_EXACTE[categorie(cat)]
    sans_type = simplifier(type_) in NOMS_VIDES or simplifier(type_) == simplifier(famille)
    if nature in ("paroi", "plafond"):  # « Mur de base » n'apprend rien, le type si
        nom = famille if sans_type else type_
    elif nature == "porteur" or (nature != "gaine" and categorie(famille) == categorie(cat)):
        nom = famille if sans_type else f"{famille} {type_}"
    else:  # famille chargeable, ou gaine dont le type ne décrit que le façonnage
        nom = famille
    # Le matériau d'une gaine dit souvent soufflage ou reprise (AS, AR).
    matiere = noeuds[-1] if len(noeuds) > rang + 3 else ""
    if re.search(r"\bgaine|\bduct", categorie(cat)) and simplifier(matiere) not in NOMS_VIDES:
        nom += f" ({matiere})"
    return nom


def lire_element(noeud, regles, candidats=(), lot_choisi=False):
    """lot_choisi : la personne a écrit elle-même le lot de ce côté du test, dans la fenêtre du plugin Revit."""
    chemin = [(n.text or "").strip() for tag in ("pathlink/node", "pathlink/path") for n in noeud.findall(tag)]
    chemin = [n for n in chemin if n]
    calque = _texte(noeud, "layer")
    fichiers = [m.group(1) for n in chemin if (m := FICHIER.match(n))]
    proprietes = {simplifier(_texte(n, "name")): _texte(n, "value")
                  for tag in ("objectattribute", "smarttags/smarttag") for n in noeud.findall(tag)}

    identifiant = ""
    for nom, valeur in proprietes.items():
        chiffres = re.search(r"\d+", valeur)
        if chiffres and re.search(r"\bid\b", nom) and "guid" not in nom:
            identifiant = chiffres.group()
            break

    # Le nom du fichier et celui du niveau (« Toiture », « Dalle haute ») ne disent rien de l'élément.
    dans_maquette = [n for n in chemin if not FICHIER.match(n) and n != calque and simplifier(n) not in ("file", "fichier")]
    utiles = [n for n in dans_maquette if simplifier(n) not in NOMS_VIDES]
    nom = nom_revit(dans_maquette) or next((v for k, v in proprietes.items()
                if re.search(r"(item|element).*(name|nom)|(name|nom).*(item|element)", k) and v), "")
    if simplifier(nom) in NOMS_VIDES:
        nom = utiles[-1] if utiles else ""
    e = Element(id=identifiant, nom=nom, fichier=fichiers[-1] if fichiers else "", chemin=chemin, calque=calque,
                famille=trouver_famille(utiles + [nom]), categorie=simplifier(dans_maquette[0]) if dans_maquette else "")
    e.famille = next((f for f, mots in regles.get("types", {}).items() if any(contient_mot(nom, m) for m in mots)), e.famille)
    taille = [_nombre(v) for v in noeud.get("taille_m", "").split(" x ")]
    e.taille = tuple(taille) if len(taille) == 3 and None not in taille else None
    e.copie = noeud.get("copie", "")
    # Des réseaux copiés dans la maquette de synthèse sont tous dans le même fichier : son nom ne dit pas leur lot.
    e.lot = candidats[0] if lot_choisi and len(candidats) == 1 else attribuer_lot(e, [nom, *utiles], regles, list(candidats))
    # Sans catégorie, un élément d'un lot technique reste au moins un réseau.
    if e.famille == "autre" and set(e.lot.split(" ou ")) <= set(regles.get("reglages", {}).get("reseaux", [])):
        e.famille = "calorifuge" if re.search(r"\bisola(tion|nt)", simplifier(nom)) else "reseau"
    return e


def lire_rapport(chemin, regles):
    """Renvoie (clashs, noms des tests, alertes, origine)."""
    try:
        racine = ET.parse(chemin).getroot()
    except ET.ParseError as e:
        raise SystemExit(f"{chemin} n'est pas un XML lisible ({e}). Vérifie que le format choisi est bien XML.")
    tests = list(racine.iter("clashtest"))
    if not tests:
        raise SystemExit(f"{chemin} ne contient aucun test de clash. Il faut le rapport de l'onglet Rapport du "
                         "Clash Detective, au format XML, et non l'export des tests.")

    lot_xml = racine.find(".//batchtest")
    unite = (racine.get("units") or (lot_xml.get("units") if lot_xml is not None else "") or "").lower()
    alertes = []
    if unite not in METRES:
        alertes.append(f"Unité du rapport inconnue ({unite or 'absente'}) : mètres supposés.")
    echelle = METRES.get(unite, 1.0)
    origine = lire_origine(racine, echelle)
    clashs, incomplets, sans_detail, replies = [], 0, 0, 0

    def lire_resultat(noeud, test, groupe):
        nonlocal incomplets
        # Dans un rapport, le premier élément vient du côté gauche du test (Sélection A), le second du droit.
        cotes = [lots_du_cote(test, cote, regles.get("lots", {})) for cote in ("left", "right")]
        objets = [lire_element(o, regles, c, origine.revit)
                  for o, c in zip(noeud.findall("clashobjects/clashobject"), [*cotes, []])]
        if len(objets) != 2:
            incomplets += 1
            return
        distance = _nombre(noeud.get("distance"))
        pos = noeud.find("clashpoint/pos3f")
        xyz = tuple(_nombre(pos.get(k)) for k in "xyz") if pos is not None else (None,)
        repere, _, niveau = f' {_texte(noeud, "gridlocation")}'.rpartition(" : ")  # sans files, le texte commence par « : »
        if not niveau.strip():
            niveau = next((o.calque for o in objets if o.calque), "")
        niveau = regles.get("niveaux", {}).get(niveau.strip(), niveau)
        clashs.append(Clash(
            test=test.get("name", ""), type_test=(test.get("test_type") or "").lower(),
            nom=noeud.get("name", ""), guid=noeud.get("guid", ""), statut=(noeud.get("status") or "").lower(),
            distance_mm=None if distance is None else distance * echelle * 1000,
            point=None if None in xyz else tuple(v * echelle for v in xyz),
            repere=repere.strip(), niveau=niveau.strip(), groupe=groupe, a=objets[0], b=objets[1],
            passage=lire_passage(noeud.find("passage"), echelle)))

    def parcourir(noeud, test, groupe=""):
        nonlocal sans_detail, replies
        for enfant in noeud:
            if enfant.tag == "clashresult":
                lire_resultat(enfant, test, groupe)
            elif enfant.tag == "clashgroup":
                nom = enfant.get("name", "")
                if enfant.find(".//clashresult") is not None:
                    parcourir(enfant, test, nom)
                elif enfant.find("clashobjects") is not None:
                    replies += 1
                    lire_resultat(enfant, test, nom)
                else:
                    sans_detail += 1
            elif enfant.tag == "clashresults":
                parcourir(enfant, test, groupe)

    for test in tests:
        parcourir(test, test)

    if incomplets:
        alertes.append(f"{incomplets} clash(s) sans leurs deux éléments : non traités.")
    if sans_detail:
        alertes.append(f"{sans_detail} groupe(s) Navisworks exportés sans le détail de leurs clashs : non traités. "
                       "Dans l'onglet Rapport, inclus les clashs individuels des groupes.")
    if replies:
        alertes.append(f"{replies} groupe(s) Navisworks exportés sur une seule ligne : chacun compte pour 1 clash et un "
                       "seul de ses conflits est décrit, les autres sont cachés. Dans l'onglet Rapport, demande aussi "
                       "les clashs individuels.")
    elements = [e for c in clashs for e in (c.a, c.b)]
    if elements and not any(e.chemin for e in elements):
        alertes.append("Chemin des éléments absent du rapport : les noms affichés sont ceux des matériaux, et la "
                       "distinction entre poutre, voile ou dalle est impossible. Coche « Chemin de l'élément » à l'export.")
    sans_id = sum(1 for c in clashs if not (c.a.id and c.b.id))
    if sans_id:
        alertes.append(f"{sans_id} clash(s) sans ID d'élément : comparaison d'une semaine à l'autre moins fiable.")
    inconnus = sorted({e.fichier or "(maquette non indiquée)" for e in elements if e.lot == LOT_INCONNU})
    if inconnus:
        alertes.append("Lot non reconnu pour : " + ", ".join(inconnus) + ". À ajouter dans [lots].")
    hesitants = [e for e in elements if " ou " in e.lot]
    for fichier, lot in sorted({(e.fichier, e.lot) for e in hesitants if e.fichier}):
        alertes.append(f"Maquette à rattacher à un lot ({lot}) : {fichier}. Ajoute son code dans [lots].")
    sans_fichier = {e.cle: f"{e.nom} (ID {e.id})" for e in hesitants if not e.fichier}
    if sans_fichier:
        alertes.append(f"{len(sans_fichier)} élément(s) de lot incertain ({', '.join(sorted({e.lot for e in hesitants}))}) : "
                       + ", ".join(list(sans_fichier.values())[:8]) + ("…" if len(sans_fichier) > 8 else "")
                       + ". Le chemin de l'élément dans l'export donnerait le lot.")
    exemplaires = defaultdict(list)
    for c in clashs:
        for e in (c.a, c.b):
            if e.famille == "equipement" and e.id and c.point:
                exemplaires[e.cle, e.nom].append(c.point)
    partages = [nom for (_, nom), points in exemplaires.items() if any(math.dist(points[0], p) > 5 for p in points)]
    if partages:
        alertes.append(f"{len(partages)} appareil(s) ont le même ID pour plusieurs exemplaires ({', '.join(sorted(set(partages))[:5])}"
                       f"{'…' if len(set(partages)) > 5 else ''}) : « Sélectionner par ID » ne dira pas lequel. Sers-toi du "
                       "repère et des coordonnées de l'onglet Détail.")
    # Un jeu vide donne 0 clash, comme si tout allait bien.
    jeux = {t: {n.strip() for loc in t.iter("locator") for n in (loc.text or "").split(";") if n.strip()} for t in tests}
    vus = set().union(*(j for t, j in jeux.items() if t.find(".//clashobjects") is not None))
    muets = sorted({n.rsplit("/", 1)[-1] for j in jeux.values() for n in j - vus}) if vus else []
    if origine.revit:
        # Le plugin dit combien d'objets il a lus : 0 clash n'est suspect que si la maquette est vide à cet endroit.
        vides = sorted({n.rsplit("/", 1)[-1] for t in tests for cote in ("left", "right") if t.find(cote) is not None
                        and t.find(cote).get("elements") == "0" for n in [t.findtext(f"{cote}/clashselection/locator") or ""]})
        if vides:
            alertes.append(f"Aucun objet dans la zone contrôlée pour : {', '.join(vides)}. Leurs 0 clash ne prouvent rien : vérifie le "
                           "niveau choisi et que la maquette est bien à sa place.")
        sans_forme = [(n.text or "sans catégorie", int(n.get("nombre", 0))) for n in racine.iter("sans_forme")]
        if sans_forme:
            alertes.append(f"{sum(n for _, n in sans_forme)} objet(s) sans volume dans Revit, donc non contrôlés : "
                           + ", ".join(f"{nom} ({n})" for nom, n in sans_forme[:6]) + ("…" if len(sans_forme) > 6 else "") + ".")
        # Un volume qui n'est pas de la matière (lumière, zone de dégagement) touche tout ce qui l'entoure.
        appareils = Counter(e.nom for c in clashs for e in (c.a, c.b) if e.famille == "equipement")
        for nom, n in appareils.items():
            if n >= 50 and n * 5 >= len(clashs):
                ids = {e.id for c in clashs for e in (c.a, c.b) if e.nom == nom}
                alertes.append(f"« {nom} » cause {n} clashs sur {len(clashs)}, pour {len(ids)} appareil(s) : sa famille contient sans doute un "
                               f"volume qui n'est pas de la matière, comme la lumière d'un luminaire. Regarde l'ID {min(ids)} avant de t'y fier.")
        origine.maquette = sans_indice(racine.get("filename", ""))
        cotes = [(t.get("name", ""), [t.find(c) for c in ("left", "right") if t.find(c) is not None]) for t in tests]
        origine.muets = {nom for nom, _ in cotes} - {nom for nom, cs in cotes if all(c.get("elements") != "0" for c in cs)}
        par_lot = defaultdict(set)
        for t in tests:
            for c in ("left", "right"):
                for lot in lots_du_cote(t, c, regles.get("lots", {})) if t.find(c) is not None else ():
                    par_lot[lot].add(t.find(c).get("ouverte"))
        origine.copies_seules = {lot for lot, ouvertes in par_lot.items() if ouvertes == {"oui"}}
        copies = racine.find("copies")
        if copies is not None and copies.get("remplaces") != "0":
            alertes.append(f"{copies.get('remplaces')} objet(s) des liens ne sont plus comptés, car leur copie dans la maquette ouverte les remplace "
                           f"(dont {copies.get('deplaces')} déplacés ou modifiés).")
        if copies is not None and copies.get("sans_original", "0") != "0":
            alertes.append(f"{copies.get('sans_original')} réseau(x) copiés n'ont pas d'original reconnu dans les liens : nouveaux, ou très modifiés. "
                           "Pour ceux-là, l'ancien emplacement compte peut-être encore.")
        demolis = racine.find("demolis")
        if demolis is not None:
            alertes.append(f"{demolis.get('nombre')} objet(s) marqués démolis dans Revit, non contrôlés.")
    elif muets:
        alertes.append(f"Aucun clash dans aucun test pour : {', '.join(muets)}. Vérifie dans Navisworks que ce jeu contient bien "
                       "des éléments.")
    autres = Counter(e.nom for e in elements if e.famille == "autre"
                     and not any(contient_mot(e.nom, m) for m in ("reservation", "reservations", "rsv")))
    if autres:
        alertes.append(f"{sum(autres.values())} élément(s) de nature non reconnue, dont : "
                       + ", ".join(n or "(sans nom)" for n, _ in autres.most_common(5)))
    return clashs, {t.get("name", "") for t in tests}, alertes, origine


def sans_indice(fichier):
    """« PRJ_SYN_02_0001.rvt » et « PRJ_SYN_02_0002.rvt » : la même maquette."""
    return re.sub(r"\d+", "", simplifier(fichier)).removesuffix(".rvt")


def lire_origine(racine, echelle):
    if racine.get("source") != "plugin-revit":
        return Origine()
    origine = Origine(revit=True)
    zone = racine.find("zone")
    if zone is not None:
        origine.bas, origine.haut = _nombre(zone.get("bas")) * echelle, _nombre(zone.get("haut")) * echelle
        origine.contour = [[_nombre(p.get("x")) * echelle, _nombre(p.get("y")) * echelle, 0.0] for p in zone.iter("point")]
    origine.trous = [json.loads(t.text) for t in racine.findall("trous")]
    return origine


def lire_passage(noeud, echelle):
    if noeud is None:
        return None
    axe = noeud.find("axe")
    rond, largeur, hauteur = noeud.get("forme") == "rond", noeud.get("largeur_mm"), noeud.get("hauteur_mm")
    traverse = noeud.get("traverse")
    petit, grand = sorted((float(largeur), float(hauteur)))
    if traverse == "oui" and grand >= 1000 and grand >= 8 * petit:
        traverse = "le long"  # une bande longue et mince : le réseau est couché dans l'épaisseur, il ne la perce pas
    return {"traverse": traverse, "section": f"Ø{largeur}" if rond else f"{largeur} x {hauteur}",
            "axe": tuple(round(_nombre(axe.get(k)) * echelle, 3) for k in "xyz")}


# --------------------------------------------------------------------------- tri

def charger_regles(chemin):
    try:
        regles = tomllib.loads(Path(chemin).read_text(encoding="utf-8-sig"))
    except (OSError, tomllib.TOMLDecodeError) as e:
        raise SystemExit(f"Règles illisibles ({chemin}) : {e}")
    declares = set(regles.get("lots", {}))
    cites = {"reglages.reseaux": regles.get("reglages", {}).get("reseaux", []),
             "reglages.a_part": regles.get("reglages", {}).get("a_part", []),
             "familles": [x for v in regles.get("familles", {}).values() for x in v]}
    for endroit, noms in cites.items():
        if set(noms) - declares:
            raise SystemExit(f"Règles, {endroit} : lot absent de [lots] : {', '.join(sorted(set(noms) - declares))}.")
    connues = {"nom", "tri", "entre", "enfoncement_sous_mm", "isolant_seul", "traverse", "mots", "sauf_mots", "test",
               "lot", "meme_categorie", "horizontal"}
    inconnues = set(regles) - {"reglages", "lots", "niveaux", "familles", "types", "regles"}
    if set(regles.get("types", {})) - FAMILLES:
        raise SystemExit(f"Règles, types : famille inconnue {', '.join(sorted(set(regles['types']) - FAMILLES))}.")
    if inconnues:
        raise SystemExit(f"Règles : partie inconnue {', '.join(sorted(inconnues))}.")
    for r in regles.get("regles", []):
        nom = r.get("nom", "(sans nom)")
        if r.get("tri") not in TRIS:
            raise SystemExit(f"Règle « {nom} » : tri doit valoir {', '.join(TRIS)}.")
        if set(r) - connues:
            raise SystemExit(f"Règle « {nom} » : champ inconnu {', '.join(sorted(set(r) - connues))}.")
        if "lot" in r and r["lot"] not in declares:
            raise SystemExit(f"Règle « {nom} » : lot absent de [lots] : {r['lot']}.")
        if set(_liste(r.get("traverse", []))) - {"oui", "en partie", "non", "le long"}:
            raise SystemExit(f"Règle « {nom} » : traverse doit valoir oui, en partie ou non.")
        entre = r.get("entre")
        if entre is not None and (len(entre) != 2 or {f for cote in entre for f in _liste(cote)} - FAMILLES - {"tout"}):
            raise SystemExit(f"Règle « {nom} » : entre doit citer deux familles parmi tout, "
                             + ", ".join(sorted(FAMILLES)) + ".")
        if not set(r) - {"nom", "tri"} and r["tri"] == IGNORER:
            raise SystemExit(f"Règle « {nom} » : sans condition, elle écarterait tous les clashs.")
    return regles


def _liste(valeur):
    return [valeur] if isinstance(valeur, str) else valeur


def _est(element, familles):
    return any(f == "tout" or element.famille == f or (f == "reseau" and element.famille in RESEAUX)
               for f in _liste(familles))


def _horizontal(element):
    """Vrai pour un réseau bien plus long que haut. Un coude ou un appareil ne l'est pas."""
    x, y, z = element.taille
    return z < max(x, y) / 2


def correspond(regle, c, isolant_seul=False):
    if regle.get("isolant_seul") and not isolant_seul:
        return False
    if "entre" in regle:
        f, g = regle["entre"]
        if not ((_est(c.a, f) and _est(c.b, g)) or (_est(c.a, g) and _est(c.b, f))):
            return False
    if "traverse" in regle and (c.passage or {}).get("traverse") not in _liste(regle["traverse"]):
        return False
    if "enfoncement_sous_mm" in regle:
        # Un doublon a une distance nulle et un test de jeu une distance positive : ce ne sont pas des contacts.
        if not c.type_test.startswith("hard") or c.distance_mm is None or c.distance_mm > 0:
            return False
        if -c.distance_mm >= regle["enfoncement_sous_mm"] - 1e-6:
            return False
    cotes = [e for e in (c.a, c.b) if "lot" not in regle or e.lot == regle["lot"]]  # avec « lot », les mots visent l'élément de ce lot
    if not cotes:
        return False
    if regle.get("meme_categorie") and not (c.a.categorie and c.a.categorie == c.b.categorie):
        return False
    if "horizontal" in regle and not any(x.taille and _horizontal(x) == regle["horizontal"]
                                         for x in (c.a, c.b) if x.famille in RESEAUX):
        return False
    noms = " / ".join(x for e in cotes for x in (e.nom, *e.chemin, e.id))
    if "mots" in regle and not any(contient_mot(noms, m) for m in regle["mots"]):
        return False
    if "sauf_mots" in regle and any(contient_mot(noms, m) for m in regle["sauf_mots"]):
        return False
    return "test" not in regle or simplifier(regle["test"]) in simplifier(c.test)


ANCIENNE_PLACE = "Peut-être l'ancienne place d'un réseau que tu as copié et déplacé"


def trier(clashs, regles):
    contacts = defaultdict(list)
    frequence = Counter(e.cle for c in clashs for e in (c.a, c.b))
    for c in clashs:
        orienter(c, frequence)

    def seul(c):
        """Un isolant dont ni le tuyau ni la gaine ne touche la même paroi, à moins d'un mètre."""
        x, y = orienter(c)
        if x.famille != "calorifuge" or not c.point:
            return False
        dedans = "gaine" if re.search(r"\bgaine|\bduct", categorie(" / ".join([x.nom, *x.chemin]))) else "canalisation"
        voisins = [(math.dist(c.point, h.point), i, h) for i, h in enumerate(contacts[x.lot, y.cle])
                   if orienter(h)[0].famille == dedans]
        ecart, _, c.hote = min(voisins, default=(math.inf, 0, None))
        if ecart > 1:
            c.hote = None
        return c.hote is None

    # Les isolants en dernier : leur tri dépend de celui du réseau qu'ils entourent.
    for c in sorted(clashs, key=lambda c: "calorifuge" in (c.a.famille, c.b.famille)):
        if c.statut == "approved":
            c.tri, c.raison = IGNORER, "Déjà approuvé dans Navisworks"
            continue
        isole = seul(c)
        regle = next((r for r in regles.get("regles", []) if correspond(r, c, isole)), None)
        c.tri, c.raison = (regle["tri"], regle["nom"]) if regle else (ARBITRER, "Aucune règle ne correspond")
        if c.tri == RESERVATION and c.hote and c.hote.tri == ARBITRER:  # sa gaine touche la paroi sans la traverser
            c.tri, c.raison = c.hote.tri, c.hote.raison
        copie = c.a.copie or c.b.copie
        if copie and c.tri != IGNORER:
            c.tri, c.raison = ARBITRER, f"{ANCIENNE_PLACE} (copie ID {copie})"
        x, y = orienter(c)
        if c.point and x.famille != "calorifuge":
            contacts[x.lot, y.cle].append(c)


def traversees_ecartees(clashs, regles):
    """Un seuil d'enfoncement trop haut écarte de vraies réservations : on le signale."""
    seuils = {r["nom"]: r["enfoncement_sous_mm"] for r in regles.get("regles", [])
              if r["tri"] == IGNORER and "enfoncement_sous_mm" in r}
    n = Counter(c.raison for c in clashs if c.tri == IGNORER and seuils.get(c.raison, 0) > 10
                and any(_est(x, "reseau") and y.famille in ("paroi", "cloison") for x, y in ((c.a, c.b), (c.b, c.a))))
    return [f"La règle « {nom} » écarte {k} traversée(s) de mur, dalle ou cloison. Pour une traversée, l'enfoncement "
            "vaut à peu près le diamètre du réseau : une réservation est sans doute nécessaire quand même. "
            "Place cette règle après celles des traversées." for nom, k in n.items()]


# --------------------------------------------------------------------------- trous relevés dans Revit

ETATS_TROU = (TROU_ABSENT, TROU_REFUSE, TROU_FAUX, TROU_VOISIN, TROU_BORD, TROU_POSE, TROU_PRESENT, TROU_INCONNU) = (
    "Aucun trou", "Réservation refusée ou supprimée", "Trop petit ou décalé", "Trou à côté", "Au bord de la paroi",
    "Réservation posée, pas percée", "Trou présent", "Non contrôlé")
MARGE_TROU_M = 0.05    # le point de clash n'est pas exactement au bord du trou
DEDANS_M = 0.02
VOISIN_M = 0.5         # plus loin, le trou est pour un autre réseau
HORS_PAROI_M = 1.0     # un clash plus loin que ça de « sa » paroi : pas le bon repère, ou pas la bonne paroi


def lire_trous(chemin):
    """Fichier du plugin Revit « Lister les trous »."""
    try:
        donnees = json.loads(Path(chemin).read_text(encoding="utf-8-sig"))
    except (OSError, ValueError) as e:
        raise SystemExit(f"Liste des trous illisible ({chemin}) : {e}")
    if not isinstance(donnees, dict) or donnees.get("format") != "trous-revit":
        raise SystemExit(f"{chemin} n'est pas une liste de trous. Il faut le fichier .json du plugin « Lister les trous », "
                         "pas le .csv.")
    return donnees


def distance_contour(p, contour):
    """Distance du point au bord du contour, vue dans l'axe de la paroi. Négative à l'intérieur."""
    n = [0.0, 0.0, 0.0]
    for a, b in zip(contour, contour[1:] + contour[:1]):
        n[0] += (a[1] - b[1]) * (a[2] + b[2])
        n[1] += (a[2] - b[2]) * (a[0] + b[0])
        n[2] += (a[0] - b[0]) * (a[1] + b[1])
    # Deux axes dans le plan de la paroi.
    longueur = math.hypot(*n)
    n = [v / longueur for v in n]
    u = [n[1], -n[0], 0.0] if abs(n[2]) < 0.9 else [0.0, n[2], -n[1]]
    longueur = math.hypot(*u)
    u = [v / longueur for v in u]
    v = [n[1] * u[2] - n[2] * u[1], n[2] * u[0] - n[0] * u[2], n[0] * u[1] - n[1] * u[0]]
    plan = [tuple(sum((q[i] - p[i]) * axe[i] for i in range(3)) for axe in (u, v)) for q in contour]
    proche, dedans = math.inf, False
    for (x1, y1), (x2, y2) in zip(plan, plan[1:] + plan[:1]):
        dx, dy = x2 - x1, y2 - y1
        t = max(0.0, min(1.0, -(x1 * dx + y1 * dy) / (dx * dx + dy * dy or 1)))
        proche = min(proche, math.hypot(x1 + t * dx, y1 + t * dy))
        if (y1 > 0) != (y2 > 0) and x1 - y1 * dx / dy > 0:
            dedans = not dedans
    return -proche if dedans else proche


def taille_trou(t):
    return f"Ø{t['largeur_mm']}" if t["forme"] == "rond" else f"{t['largeur_mm']} x {t['hauteur_mm']}"


def distance_boite(p, centre, axes):
    """Distance du point à une boîte, donnée par son centre et ses trois demi-côtés. 0 à l'intérieur."""
    carre = 0.0
    for a in axes:
        demi = math.hypot(*a)
        carre += max(0.0, abs(sum((p[i] - centre[i]) * a[i] for i in range(3))) / demi - demi) ** 2
    return math.sqrt(carre)


def etat_reservation(point, enfoncement_m, etat, reservations):
    """Corrige l'état d'un clash si un objet de réservation est posé là sans percer la paroi. None sinon."""
    ecart, r = min(((distance_boite(point, r["centre"], r["axes"]), r) for r in reservations), key=lambda x: x[0], default=(math.inf, None))
    if etat == TROU_PRESENT or not r:
        return None
    if ecart <= MARGE_TROU_M + min(enfoncement_m, 0.1):
        cases = simplifier(" ".join(r["cases"]))
        avis = [mot for racine, mot in (("refus", "refusée"), ("suppr", "supprimée"), ("valid", "validée")) if racine in cases]
        refusee = "refusée" in avis or "supprimée" in avis
        return TROU_REFUSE if refusee else TROU_POSE, f"{taille_trou(r)} mm, {''.join(f'{a}, ' for a in avis)}ID {r['id']}"
    if etat == TROU_ABSENT and ecart <= VOISIN_M:
        return TROU_VOISIN, f"réservation {taille_trou(r)} mm posée mais pas percée, à {round(ecart * 100)} cm, ID {r['id']}"
    return None


def etat_du_trou(point, enfoncement_m, paroi):
    """(état, détail) pour un clash dans une paroi. Le point et les contours sont dans le même repère."""
    marge = MARGE_TROU_M + min(enfoncement_m, 0.1)
    ecart, trou = min(((distance_contour(point, t["contour"]), t) for t in paroi["trous"]), key=lambda x: x[0],
                      default=(math.inf, None))
    detail = ""
    if trou:
        detail = f"trou {taille_trou(trou)} mm" + ("" if trou["traversant"] else ", vu d'un seul côté")
        detail += f", à {max(0, round(ecart * 100))} cm" if ecart > DEDANS_M else ""
    if ecart < -DEDANS_M:
        return TROU_PRESENT, detail
    if ecart <= marge:
        return TROU_FAUX, detail
    # Une dalle peut couper la face d'un mur en plusieurs morceaux : il suffit d'être loin du bord de l'un d'eux.
    if max((-distance_contour(point, b) for b in paroi["bords"]), default=math.inf) <= marge:
        return TROU_BORD, ""
    if ecart <= VOISIN_M:
        return TROU_VOISIN, detail
    return TROU_ABSENT, ""


def _plus_grand(section, trou):
    """Vrai si le réseau (« Ø218 », « 570 x 470 ») ne tient pas dans le trou (« trou Ø200 mm »)."""
    a, b = (sorted(map(float, re.findall(r"\d+", texte or "")[:2])) for texte in (str(section or ""), trou))
    return bool(a and b) and (a[0] > b[0] or a[-1] > b[-1])


def comparer_trous(clashs, listes, revit=False):
    """Note pour chaque clash avec une paroi si un trou existe dans Revit. Ne change pas le tri. Renvoie des alertes."""
    alertes, traites = [], set()
    # Un radier est un porteur et figure dans la liste ; une poutre, non : elle n'est pas comparée.
    listees = {i for liste in listes for i in liste["parois"]}
    concernes = [(c, y) for c in clashs for x, y in [orienter(c)] if c.point and y.id and x.famille in RESEAUX
                 and (y.famille in ("paroi", "cloison") or y.id in listees)]
    for liste in listes:
        maquette, parois = liste["maquette"], liste["parois"]
        touches = [(c, y, parois[y.id]) for c, y in concernes if y.id in parois and id(c) not in traites]
        lus = [x for x in touches if x[2].get("bords")]

        def placer(contour, repere):
            o, ax, ay = repere
            return [[o[0] + p[0] * ax[0] + p[1] * ay[0], o[1] + p[0] * ax[1] + p[1] * ay[1], o[2] + p[2]] for p in contour]

        def ecarts(repere):
            """Distance de chaque clash à la boîte qui entoure sa paroi."""
            for c, _, paroi in lus:
                points = [p for b in paroi["bords"] for p in placer(b, repere)]
                yield math.hypot(*(max(min(q[i] for q in points) - c.point[i], c.point[i] - max(q[i] for q in points), 0)
                                   for i in range(3)))
        mesures = {nom: sorted(ecarts(repere)) for nom, repere in liste["reperes"].items()} if lus else {}
        nom = min(mesures, key=lambda n: mesures[n][len(mesures[n]) // 2], default=None)
        if not nom:
            alertes.append(f"Aucun mur ni dalle de {maquette} dans les clashs : la liste des trous n'a servi à rien. "
                           "Vient-elle de la bonne maquette ?")
            continue
        if mesures[nom][len(mesures[nom]) // 2] > HORS_PAROI_M:
            alertes.append(f"Les coordonnées de {maquette} et celles du rapport ne se correspondent pas : trous non comparés.")
            continue

        repere, places = liste["reperes"][nom], {}
        zero = placer([[0, 0, 0]], repere)[0]
        posees = [{**r, "centre": placer([r["centre"]], repere)[0],
                   "axes": [[a[i] - zero[i] for i in range(3)] for a in placer(r["axes"], repere)]}
                  for r in liste.get("reservations", []) if r["percee"] is not True]
        if "reservations" not in liste:
            alertes.append(f"La liste de {maquette} vient de la première version du plugin : elle ne dit pas si une réservation est "
                           "posée sans être percée. Refais-la avec la nouvelle version avant de conclure « Aucun trou ».")
        for (c, y, paroi), ecart in zip(lus, ecarts(repere)):
            if ecart > HORS_PAROI_M:
                continue
            if y.id not in places:
                places[y.id] = {"bords": [placer(b, repere) for b in paroi["bords"]],
                                "trous": [{**t, "contour": placer(t["contour"], repere)} for t in paroi["trous"]]}
            enfoncement = max(0.0, -(c.distance_mm or 0) / 1000)
            c.trou, c.trou_detail = etat_du_trou(c.point, enfoncement, places[y.id])
            if revit and c.trou == TROU_PRESENT and "un seul côté" in c.trou_detail and (c.passage or {}).get("traverse") == "oui":
                # Le réseau traverse quand même de la matière. Petit, c'est un trou borgne. Grand, c'est la jonction avec un autre mur.
                petit = max((float(v) for v in re.findall(r"\d+", c.trou_detail)), default=0) <= 1000
                c.trou, c.trou_detail = (TROU_FAUX, c.trou_detail) if petit else (TROU_ABSENT, "")
            elif revit and c.trou == TROU_PRESENT and _plus_grand((c.passage or {}).get("section"), c.trou_detail):
                c.trou = TROU_FAUX
            elif revit and c.trou == TROU_PRESENT and (c.passage or {}).get("traverse") != "oui":
                c.trou = TROU_FAUX  # le plugin lit la paroi avec ses trous : s'il voit un contact dans un trou, c'est que le réseau en touche le bord
            c.trou, c.trou_detail = etat_reservation(c.point, enfoncement, c.trou, posees) or (c.trou, c.trou_detail)
            traites.add(id(c))
        fichiers = Counter(y.fichier for c, y, _ in lus if id(c) in traites and y.fichier)
        for c, y, paroi in touches:
            if id(c) not in traites and (paroi.get("non_lu") or y.fichier in fichiers):
                c.trou, c.trou_detail = TROU_INCONNU, paroi.get("non_lu", "paroi déplacée depuis")
                traites.add(id(c))
        absentes = {y.id for c, y in concernes if y.fichier in fichiers and y.id not in parois}
        for c, y in concernes:
            if y.id in absentes and y.fichier in fichiers:
                c.trou, c.trou_detail = TROU_INCONNU, "paroi absente de la liste"
        if absentes:
            alertes.append(f"{len(absentes)} paroi(s) du rapport absente(s) de {maquette} : {', '.join(sorted(absentes)[:8])}"
                           f"{'…' if len(absentes) > 8 else ''}. Supprimées ou redessinées depuis ?")
        # Une copie locale s'appelle « maquette_utilisateur ».
        autres = [f for f in fichiers if not simplifier(maquette).startswith(simplifier(re.sub(r"\.[a-z]+$", "", f, flags=re.I)))]
        if autres:
            alertes.append(f"Le rapport utilise {', '.join(autres)}, mais les trous viennent de {maquette}. Si l'indice est plus "
                           "récent, les trous sont à jour et les clashs ne le sont pas : recharge la maquette dans Navisworks.")
        presents = sum(c.trou == TROU_PRESENT for c, _, _ in lus)
        if presents and revit:
            alertes.append(f"{presents} clash(s) tombe(nt) dans un trou qui existe : regarde-les dans la maquette, le plugin a pu se tromper.")
        elif presents:
            alertes.append(f"{presents} clash(s) tombe(nt) dans un trou qui existe dans Revit : la maquette chargée dans "
                           "Navisworks est sans doute plus ancienne.")
    return alertes


# --------------------------------------------------------------------------- regroupement

def orienter(c, frequence=None):
    """Côté 1 et côté 2 d'un clash : le réseau d'abord ; entre deux réseaux, par ordre de lot."""
    if hasattr(c, "_sens"):
        return c._sens
    ra, rb = c.a.famille in RESEAUX, c.b.famille in RESEAUX
    if ra != rb:
        a_d_abord = ra
    elif ra:
        a_d_abord = (c.a.lot, c.a.cle) <= (c.b.lot, c.b.cle)
    else:
        f = frequence or {}
        a_d_abord = (f.get(c.a.cle, 0), c.a.cle) >= (f.get(c.b.cle, 0), c.b.cle)
    c._sens = (c.a, c.b) if a_d_abord else (c.b, c.a)
    return c._sens


def regrouper(clashs, reglages):
    proche = reglages.get("distance_regroupement_m", 0.5)
    croisement = reglages.get("distance_reseaux_m", 5)
    frequence = Counter(e.cle for c in clashs for e in (c.a, c.b))
    parent = list(range(len(clashs)))

    def racine(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    premiers, voisinages = {}, defaultdict(list)
    for i, c in enumerate(clashs):
        x, y = orienter(c, frequence)
        entre_reseaux = x.famille in RESEAUX and y.famille in RESEAUX
        if c.tri == IGNORER:  # une ligne par motif, lots et niveau
            cle = (c.tri, c.raison, x.lot, y.lot, c.niveau)
        elif c.tri == RESERVATION and not c.point:  # un réseau qui traverse 3 murs = 3 réservations
            cle = (c.tri, x.cle, y.cle)
        elif c.tri == RESERVATION or x.famille == "equipement" and c.point:  # une réservation, un appareil = un endroit
            cle = (i,)
        elif entre_reseaux and c.point:  # entre réseaux, un sujet = un endroit : voir plus bas
            cle = (i,)
        else:  # un réseau qui touche 12 poutres = 1 arbitrage
            cle = (c.tri, x.cle, y.lot)
        parent[racine(i)] = racine(premiers.setdefault(cle, i))
        if not c.point or c.tri == IGNORER:
            continue
        if entre_reseaux:
            # Même endroit, ou même élément touché un peu plus loin.
            voisinages[(c.tri, x.lot, y.lot), proche].append(i)
            for e in (x, y):
                voisinages[(c.tri, x.lot, y.lot, e.cle), croisement].append(i)
        else:
            # Une gaine, son coude et son calorifuge au même endroit de la même poutre : même sujet.
            voisinages[(c.tri, x.lot, y.cle), proche].append(i)
            if c.tri == RESERVATION:  # un voile et son doublage, ou un voile dessiné par deux lots : un seul trou
                voisinages[(c.tri, x.cle), proche].append(i)
            elif x.famille == "equipement":
                voisinages[(c.tri, x.cle, y.lot), croisement].append(i)

    rangs = {id(c): i for i, c in enumerate(clashs)}
    for i, c in enumerate(clashs):
        if c.hote and c.hote.tri == c.tri != IGNORER:
            parent[racine(i)] = racine(rangs[id(c.hote)])

    for (_, distance), indices in voisinages.items():
        indices.sort(key=lambda i: clashs[i].point[0])
        for rang, i in enumerate(indices):
            for j in indices[rang + 1:]:
                if clashs[j].point[0] - clashs[i].point[0] > distance:
                    break
                if math.dist(clashs[i].point, clashs[j].point) <= distance:
                    parent[racine(j)] = racine(i)

    paquets = defaultdict(list)
    for i, c in enumerate(clashs):
        paquets[racine(i)].append(c)
    sujets = [Sujet(clashs=p) for p in paquets.values()]
    for s in sujets:
        # Un voile et son doublage font un seul trou : ce sujet reste avec la structure.
        s.a_part = next((lot for lot in reglages.get("a_part", ()) if all(lot in (c.a.lot, c.b.lot) for c in s.clashs)), "")
    sujets.sort(key=lambda s: (s.a_part, TRIS.index(s.tri), -(s.penetration_mm or 0), -len(s.clashs), s.lots, s.titre))
    return sujets


# --------------------------------------------------------------------------- comparaison

SUIVI = ("Tri validé", "Responsable", "Échéance", "Commentaire")


@dataclass
class Ancien:
    """Un sujet de la fois précédente."""
    numero: str
    ligne: dict
    traces: set = field(default_factory=set)  # (test, clé, guid, point) de chacun de ses clashs
    sorti: bool = False
    liens: set = field(default_factory=set)   # (lot, maquette) de ses réseaux

    @property
    def tests(self):
        return {test for test, *_ in self.traces}

    @property
    def reperes(self):
        return {x for _, cle, guid, _ in self.traces for x in (cle, guid) if x}


@dataclass
class Bilan:
    """Ce qui n'est plus dans la liste active."""
    sortis: list = field(default_factory=list)          # résolus, absents ou fusionnés cette fois-ci
    non_controles: list = field(default_factory=list)
    historique: list = field(default_factory=list)      # sortis lors des fois précédentes
    alertes: list = field(default_factory=list)


def anciens_depuis_sujets(sujets):
    return [Ancien(s.numero, ligne_sujet(s), {(c.test, c.cle, c.guid, c.point) for c in s.clashs},
                   liens={(e.lot, e.fichier) for c in s.clashs for e in (c.a, c.b)}) for s in sujets]


def lire_suivi(chemin):
    from openpyxl import load_workbook
    classeur = load_workbook(chemin, data_only=True)
    if not {"Sujets", "Détail"} <= set(classeur.sheetnames):
        raise SystemExit(f"{chemin} n'est pas un suivi produit par cet outil (onglets Sujets et Détail attendus).")

    def lignes(nom):
        if nom not in classeur.sheetnames:
            return []
        rangs = classeur[nom].iter_rows(values_only=True)
        entete = next(rangs, ())
        return [dict(zip(entete, r)) for r in rangs if any(v is not None for v in r)]

    a_part = [nom for nom in classeur.sheetnames if nom.startswith("Sujets ")]
    anciens = {l["N°"]: Ancien(l["N°"], l, sorti=onglet == "Sortis")
               for onglet in ("Sortis", "Non recontrôlés", *a_part, "Sujets") for l in lignes(onglet) if l.get("N°")}
    for l in lignes("Détail") + lignes("Mémoire"):
        if l.get("N°") in anciens:
            point = tuple(l.get(k) for k in ("X (m)", "Y (m)", "Z (m)"))
            anciens[l["N°"]].traces.add((l.get("Test") or "", l.get("Clé") or "", l.get("GUID") or "",
                                         None if None in point else point))
            anciens[l["N°"]].liens |= {(l.get(f"Lot {i}"), l.get(f"Fichier {i}")) for i in (1, 2) if l.get(f"Fichier {i}")}
    return list(anciens.values())


def _rang(numero):
    chiffres = re.search(r"\d+", str(numero))
    return int(chiffres.group()) if chiffres else 0


def sans_ordre(test):
    """« PLB vs ELE » et « ELE vs PLB » sont le même test."""
    return " vs ".join(sorted(test.split(" vs ")))


def comparer(sujets, anciens, tests, resolus=frozenset(), origine=Origine()):
    """Fixe l'état et le numéro de chaque sujet, et dit ce que deviennent les anciens. Renvoie un Bilan.

    tests : noms des tests du nouveau rapport. resolus : clés et GUID des clashs que Navisworks dit résolus.
    """
    bilan = Bilan()
    par_cle, par_guid, par_paire, par_element, par_lieu = (defaultdict(list) for _ in range(5))
    case = lambda p: (math.floor(p[0]), math.floor(p[1]))
    # Un test renommé ou découpé (« CVC vs PLB ELE » devient « CVC vs PLB » et « CVC vs ELE ») garde son suivi :
    # si l'ancien test n'est plus dans le rapport, la même paire d'éléments suffit à reconnaître le clash.
    paire = lambda test, cle: cle.removeprefix(f"{test} | ") if cle else ""
    for a in anciens:
        for test, cle, guid, point in a.traces:
            piste = (a, guid, point)
            if cle:
                par_cle[cle].append(piste)
            if guid:
                par_guid[guid].append(piste)
            if cle and test not in tests:
                par_paire[paire(test, cle)].append(piste)
            for i in set(paire(test, cle).split(" | ")) if cle and point and origine.revit else ():
                par_element[test if test in tests else "", i].append(piste)
    exemplaires = Counter(c.cle for s in sujets for c in s.clashs)
    for a in anciens if origine.revit else ():
        for _, cle, guid, point in a.traces:
            if point and cle not in exemplaires:  # une paire encore là garde son propre numéro
                par_lieu[case(point)].append((a, guid, point))

    def retrouver(c):
        pistes = (c.cle and par_cle.get(c.cle)) or par_guid.get(c.guid) or par_paire.get(paire(c.test, c.cle)) or []
        ecart_m = lambda p: math.dist(c.point, p[2]) if c.point and p[2] else 0
        if c.cle and (exemplaires[c.cle] > 1 or len(pistes) > 1):
            # Plusieurs exemplaires sous le même ID : le GUID, sinon l'endroit, dit duquel on parle.
            pistes = [p for p in pistes if c.guid and p[1] == c.guid] or [p for p in pistes if ecart_m(p) <= PORTEE_EXEMPLAIRE_M]
        if not pistes and c.point and origine.revit:
            # Navisworks et le plugin ne nomment pas toujours pareil les morceaux d'une famille : un même élément au même endroit suffit,
            # entre les mêmes lots. La gaine qui touche un voile et celle qui touche un luminaire juste à côté restent deux sujets.
            lots = {c.a.lot, c.b.lot}
            pistes = [p for i in (c.a.id, c.b.id) for test in (c.test, "") for p in par_element.get((test, i), ())
                      if ecart_m(p) <= 1 and set(str(p[0].ligne.get("Lots")).split(" / ")) == lots]
            if not pistes:
                # Des réseaux recopiés dans la maquette ont tous un nouvel ID : il reste l'endroit et les lots.
                x, y = case(c.point)
                pistes = [p for i in (-1, 0, 1) for j in (-1, 0, 1) for p in par_lieu.get((x + i, y + j), ())
                          if ecart_m(p) <= PORTEE_RECOPIE_M and set(str(p[0].ligne.get("Lots")).split(" / ")) == lots]
        # Un sujet encore actif l'emporte sur un sujet sorti qui aurait porté le même clash.
        return min(pistes, key=lambda p: (p[0].sorti, ecart_m(p)))[0] if pistes else None

    controles = {sans_ordre(x) for x in tests} - {sans_ordre(x) for x in origine.muets}

    def controle(a):
        """Le rapport aurait montré ce sujet s'il existait encore. Un réseau en lien n'est pas contrôlé par les seules copies de son lot."""
        return (bool(a.traces) and {sans_ordre(x) for x in a.tests} <= controles
                and (not origine.revit or all(p and origine.contient(p) for *_, p in a.traces)
                     and not any(lot in origine.copies_seules and sans_indice(f) != origine.maquette for lot, f in a.liens)))

    index = {a.numero: a for a in anciens}
    repris, destination, liens = set(), {}, []
    for s in sujets:
        votes, inedits = Counter(), 0
        for c in s.clashs:
            a = retrouver(c)
            if a:
                votes[a.numero] += 1
            else:
                inedits += 1
        for n, v in votes.items():
            if v > destination.get(n, (0, None))[0]:
                destination[n] = (v, s)
        liens.append((s, votes, inedits))

    def ecart(s, n):
        return index[n].sorti, index[n].ligne.get("Tri proposé") != s.tri

    # D'abord les sujets inchangés, puis les reclassés et les revenus. Si un ancien sujet s'est scindé,
    # celui qui garde le plus de clashs conserve le numéro.
    def priorite(lien):
        s, votes, _ = lien
        return min(((*ecart(s, n), -v) for n, v in votes.items()), default=(True, True, 0))

    for s, votes, inedits in sorted(liens, key=priorite):
        if not votes:
            continue
        ordre = sorted(votes, key=lambda n: (*ecart(s, n), -votes[n]))
        source = index[ordre[0]]
        etait_sorti, reclasse = ecart(s, source.numero)
        s.etat = REVENU if etait_sorti else RECLASSE if reclasse else PERSISTANT
        s.suivi = {k: source.ligne.get(k) for k in SUIVI}
        s.avant = {k: source.ligne.get(k) for k in ("Tri proposé", "Clashs", "Enfoncement max (mm)")}
        libre = next((n for n in ordre if n not in repris), None)
        if libre:
            s.numero = libre
            repris.add(libre)
        # Un « À ignorer » validé à la main ne doit pas masquer un sujet qui a changé ou empiré.
        if s.suivi.get("Tri validé") == IGNORER and s.tri != IGNORER:
            enfoncement = s.avant["Enfoncement max (mm)"] or 0
            pire = (s.penetration_mm or 0) > enfoncement + 10
            if s.etat != PERSISTANT or inedits or pire:
                s.suivi["Tri validé"] = None
                motif = (f"{inedits} nouveau(x) clash(s)" if inedits else
                         f"enfoncement passé de {enfoncement} à {s.penetration_mm} mm" if pire else s.etat.lower())
                bilan.alertes.append(f"{s.numero or s.titre} était validé « {IGNORER} » mais a changé ({motif}) : "
                                     "à revalider.")
        elif s.etat == RECLASSE and s.tri_final == IGNORER:
            bilan.alertes.append(f"{s.numero or s.titre} ({s.titre}) passe de « {s.avant['Tri proposé']} » à "
                                 f"« {IGNORER} » : règle « {s.raison} ».")

    suivant = max((_rang(n) for n in index), default=0) + 1
    for s in sujets:
        if not s.numero:
            s.numero = f"S-{suivant:03d}"
            suivant += 1

    jour = dt.date.today()
    for a in anciens:
        if a.numero in repris:
            continue
        if a.sorti:
            bilan.historique.append(a)
        elif a.numero in destination:
            s = destination[a.numero][1]
            a.ligne = {**a.ligne, "État": f"{FUSIONNE} dans {s.numero}", "Sorti le": jour}
            bilan.sortis.append(a)
            bilan.alertes.append(f"{a.numero} ({a.ligne.get('Sujet')}, {a.ligne.get('Tri proposé')}) est maintenant "
                                 f"compté dans {s.numero} ({s.tri_final}).")
        elif not controle(a):
            # Un test absent du nouveau rapport, un côté vide ou une autre zone ne prouve pas que ces clashs sont réglés.
            a.ligne = {**a.ligne, "État": NON_CONTROLE}
            bilan.non_controles.append(a)
        else:
            a.ligne = {**a.ligne, "État": RESOLU if a.reperes & resolus else ABSENT, "Sorti le": jour}
            bilan.sortis.append(a)
    return bilan


# --------------------------------------------------------------------------- sorties

MAX_LIGNES_WORD = 100  # par tableau : au-delà, le compte rendu devient illisible

COLONNES = ["N°", "Tri proposé", "Tri validé", "État", "Sujet", "Lots", "Niveau", "Repère", "Clashs",
            "Clashs avant", "Enfoncement max (mm)", "Enfoncement avant (mm)", "Pourquoi", "Trou dans Revit", "ID côté 1",
            "ID côté 2", "Responsable", "Échéance", "Commentaire"]
LARGEURS = [8, 14, 14, 13, 52, 12, 14, 16, 8, 8, 13, 13, 38, 30, 24, 24, 16, 12, 40]


def ligne_sujet(s):
    ici, face = s.elements
    ids = lambda elements: ";".join(dict.fromkeys(e.id for e in elements if e.id))
    reperes = list(dict.fromkeys(c.repere for c in s.clashs if c.repere))
    return {"N°": s.numero, "Tri proposé": s.tri, "État": s.etat, "Sujet": s.titre,
            "Lots": " / ".join(s.lots), "Niveau": ", ".join(s.niveaux),
            "Repère": ", ".join(reperes[:3]) + ("…" if len(reperes) > 3 else ""), "Clashs": len(s.clashs),
            "Clashs avant": s.avant.get("Clashs"), "Enfoncement max (mm)": s.penetration_mm,
            "Enfoncement avant (mm)": s.avant.get("Enfoncement max (mm)"), "Pourquoi": s.raison,
            "Trou dans Revit": s.trou or None, "ID côté 1": ids(ici), "ID côté 2": ids(face), **{k: s.suivi.get(k) for k in SUIVI}}


def decompte(bilan):
    """Lignes « titre, nombre » communes à l'Excel et à l'affichage."""
    etats = Counter(FUSIONNE if a.ligne["État"].startswith(FUSIONNE) else a.ligne["État"] for a in bilan.sortis)
    return [(titre, n) for titre, n in (
        ("Résolus (confirmés par Navisworks)", etats[RESOLU]),
        ("Absents du rapport (à confirmer)", etats[ABSENT]),
        ("Fusionnés avec un autre sujet", etats[FUSIONNE]),
        ("Non recontrôlés (test absent ou hors de la zone)", len(bilan.non_controles))) if n or titre.startswith("Résolus")]


def decompte_trous(sujets):
    """Réservations rangées selon ce que montre Revit. Vide sans liste de trous."""
    n = Counter(s.etat_trou or "Sans comparaison" for s in sujets if s.tri_final == RESERVATION)
    return [(e, n[e]) for e in (*ETATS_TROU, "Sans comparaison") if n[e]] if any(s.trou for s in sujets) else []


def ecrire_excel(chemin, sujets, bilan, alertes, source):
    from openpyxl import Workbook
    from openpyxl.formatting.rule import CellIsRule
    from openpyxl.styles import Alignment, Font, PatternFill
    from openpyxl.utils import get_column_letter
    from openpyxl.worksheet.datavalidation import DataValidation
    from openpyxl.worksheet.properties import PageSetupProperties

    entete = PatternFill("solid", fgColor="1F3A4D")
    saisie = PatternFill("solid", fgColor="FFF8E1")
    teintes = {ARBITRER: "F8D7DA", RESERVATION: "D6E9F8", IGNORER: "E9ECEF"}
    classeur = Workbook()

    def poser(cellule, valeur):
        cellule.value = valeur
        if isinstance(valeur, str) and valeur.startswith("="):
            cellule.data_type = "s"  # un nom d'élément n'est jamais une formule

    def tableau(titre, colonnes, lignes, largeurs):
        f = classeur.create_sheet(titre)
        for j, nom in enumerate(colonnes, 1):
            c = f.cell(1, j, nom)
            c.font, c.fill = Font(name="Calibri", bold=True, color="FFFFFF"), entete
            c.alignment = Alignment(wrap_text=True, vertical="center")
            f.column_dimensions[get_column_letter(j)].width = largeurs[j - 1]
        for i, ligne in enumerate(lignes, 2):
            for j, nom in enumerate(colonnes, 1):
                c = f.cell(i, j)
                poser(c, ligne.get(nom))
                c.alignment = Alignment(wrap_text=True, vertical="top")
                if nom in ("Échéance", "Sorti le"):
                    c.number_format = "dd/mm/yyyy"
        f.freeze_panes = "A2"
        f.auto_filter.ref = f"A1:{get_column_letter(len(colonnes))}{max(len(lignes) + 1, 1)}"
        f.page_setup.orientation, f.page_setup.fitToWidth, f.page_setup.fitToHeight = "landscape", 1, 0
        f.sheet_properties.pageSetUpPr = PageSetupProperties(fitToPage=True)
        return f

    def onglet_sujets(titre, lignes):
        f = tableau(titre, COLONNES, [ligne_sujet(s) for s in lignes], LARGEURS)
        f.freeze_panes = "B2"
        f.column_dimensions[get_column_letter(COLONNES.index("Trou dans Revit") + 1)].hidden = not decompte_trous(lignes)
        fin = max(len(lignes) + 1, 2)
        for nom in SUIVI:
            lettre = get_column_letter(COLONNES.index(nom) + 1)
            for i in range(2, len(lignes) + 2):
                f[f"{lettre}{i}"].fill = saisie
        for nom in ("Tri proposé", "Tri validé"):
            lettre = get_column_letter(COLONNES.index(nom) + 1)
            for tri, teinte in teintes.items():
                f.conditional_formatting.add(f"{lettre}2:{lettre}{fin}", CellIsRule(
                    operator="equal", formula=[f'"{tri}"'], fill=PatternFill("solid", bgColor=teinte)))
        liste = DataValidation(type="list", formula1=f'"{",".join(TRIS)}"', allow_blank=True)
        f.add_data_validation(liste)
        lettre = get_column_letter(COLONNES.index("Tri validé") + 1)
        liste.add(f"{lettre}2:{lettre}{fin}")

    principaux = [s for s in sujets if not s.a_part]
    groupes = sorted({s.a_part for s in sujets if s.a_part})

    # Résumé
    r = classeur.active
    r.title = "Résumé"
    r.column_dimensions["A"].width = 34
    for lettre in "BCDEFG":
        r.column_dimensions[lettre].width = 15
    r["A1"], r["A1"].font = "Suivi des clashs", Font(name="Calibri", bold=True, size=16)
    r["A2"] = f"Rapport : {source}, traité le {dt.date.today():%d/%m/%Y}"
    r.append([])
    r.append(["Tri", *ETATS, "Total sujets", "Total clashs"])
    for tri in TRIS:
        du_tri = [s for s in principaux if s.tri_final == tri]
        r.append([tri, *(sum(s.etat == e for s in du_tri) for e in ETATS),
                  len(du_tri), sum(len(s.clashs) for s in du_tri)])
    r.append(["Total", *(sum(r.cell(l, k).value for l in range(5, 8)) for k in range(2, 8))])
    for lot in groupes:
        du_lot = [s for s in sujets if s.a_part == lot]
        for tri in TRIS:
            r.append([f"À part, {lot} : {tri.lower()}", *(sum(s.etat == e and s.tri_final == tri for s in du_lot) for e in ETATS),
                      sum(s.tri_final == tri for s in du_lot), sum(len(s.clashs) for s in du_lot if s.tri_final == tri)])
    for titre, n in decompte(bilan):
        r.append([titre, *[None] * len(ETATS), n])
    r.append([])
    ligne_lots = r.max_row + 2
    r.cell(ligne_lots, 1, "Lots en conflit")
    r.cell(ligne_lots, 2, "Sujets actifs")
    paires = Counter(" / ".join(sorted(s.lots)) for s in sujets if s.tri_final != IGNORER)
    for paire, n in paires.most_common():
        r.append([paire, n])
    titres = [4, ligne_lots]
    if trous := decompte_trous(principaux):
        titres.append(r.max_row + 2)
        r.cell(titres[-1], 1, "Réservations : trou dans Revit")
        r.cell(titres[-1], 2, "Sujets")
        for ligne in trous:
            r.append(ligne)
    for l in titres:
        for c in r[l]:
            if c.value:
                c.font, c.fill = Font(name="Calibri", bold=True, color="FFFFFF"), entete
    if alertes:
        debut = r.max_row + 2
        r.cell(debut, 1, "À vérifier").font = Font(name="Calibri", bold=True)
        for i, texte in enumerate(alertes, debut + 1):
            r.merge_cells(start_row=i, end_row=i, start_column=1, end_column=7)
            poser(r.cell(i, 1), texte)
            r.cell(i, 1).alignment = Alignment(wrap_text=True, vertical="top")
            r.row_dimensions[i].height = 15 * (len(texte) // 85 + 1)

    r.page_setup.orientation, r.page_setup.fitToWidth, r.page_setup.fitToHeight = "landscape", 1, 0
    r.sheet_properties.pageSetUpPr = PageSetupProperties(fitToPage=True)
    for ligne in r.iter_rows(min_row=4, min_col=2, max_col=7):
        for c in ligne:
            c.alignment = Alignment(horizontal="right", vertical="top")

    # Sujets
    for titre, lignes in [("Sujets", principaux), *((f"Sujets {lot}", [s for s in sujets if s.a_part == lot]) for lot in groupes)]:
        onglet_sujets(titre, lignes)

    sorties = COLONNES + ["Sorti le"]
    tableau("Sortis", sorties, [a.ligne for a in bilan.sortis + bilan.historique], LARGEURS + [12])
    if bilan.non_controles:
        tableau("Non recontrôlés", COLONNES, [a.ligne for a in bilan.non_controles], LARGEURS)

    detail = [{"N°": s.numero, "Test": c.test, "Clash": c.nom, "Groupe Navisworks": c.groupe,
               "Statut Navisworks": c.statut, "Distance (mm)": None if c.distance_mm is None else round(c.distance_mm, 1),
               "Niveau": c.niveau, "Repère": c.repere,
               "X (m)": c.point and round(c.point[0], 3), "Y (m)": c.point and round(c.point[1], 3),
               "Z (m)": c.point and round(c.point[2], 3),
               "Lot 1": c.a.lot, "Élément 1": c.a.nom, "ID 1": c.a.id,
               "Calque 1": c.a.calque, "Fichier 1": c.a.fichier,
               "Lot 2": c.b.lot, "Élément 2": c.b.nom, "ID 2": c.b.id,
               "Calque 2": c.b.calque, "Fichier 2": c.b.fichier,
               "Trou dans Revit": c.trou or None, "Trou le plus proche": c.trou_detail or None,
               **({"Traverse": c.passage["traverse"], "Section du réseau (mm)": c.passage["section"],
                   **dict(zip(("Axe X (m)", "Axe Y (m)", "Axe Z (m)"), c.passage["axe"]))} if c.passage else {}),
               "Clé": c.cle, "GUID": c.guid} for s in sujets for c in s.clashs]
    colonnes = ["N°", "Test", "Clash", "Groupe Navisworks", "Statut Navisworks", "Distance (mm)", "Niveau", "Repère",
                "X (m)", "Y (m)", "Z (m)", "Lot 1", "Élément 1", "ID 1", "Calque 1", "Fichier 1",
                "Lot 2", "Élément 2", "ID 2", "Calque 2", "Fichier 2", "Trou dans Revit", "Trou le plus proche"]
    largeurs = [8, 24, 12, 18, 12, 11, 14, 12, 10, 10, 10, 12, 34, 12, 14, 26, 12, 34, 12, 14, 26, 20, 30]
    if any(c.passage for s in sujets for c in s.clashs):
        colonnes += ["Traverse", "Section du réseau (mm)", "Axe X (m)", "Axe Y (m)", "Axe Z (m)"]
        largeurs += [10, 14, 10, 10, 10]
    tableau("Détail", colonnes + ["Clé", "GUID"], detail, largeurs + [40, 38])
    # Onglet masqué : de quoi reconnaître un sujet sorti ou non recontrôlé s'il revient.
    # Un même sujet peut mêler des réseaux en lien et des copies : chaque ligne porte tous ses fichiers, deux par deux.
    def fichiers(a, i):
        liste = sorted(a.liens, key=str)
        return {f"{nom} {k + 1}": v for k, paire in enumerate(liste[2 * i:2 * i + 2]) for nom, v in zip(("Lot", "Fichier"), paire)}

    memoire = [{"N°": a.numero, "Test": test, "Clé": cle, "GUID": guid, **dict(zip(("X (m)", "Y (m)", "Z (m)"), point or ())), **fichiers(a, i)}
               for a in bilan.sortis + bilan.historique + bilan.non_controles
               for i, (test, cle, guid, point) in enumerate(sorted(a.traces, key=str))]
    tableau("Mémoire", ["N°", "Test", "Clé", "GUID", "X (m)", "Y (m)", "Z (m)", "Lot 1", "Fichier 1", "Lot 2", "Fichier 2"], memoire,
            [8, 24, 40, 38, 10, 10, 10, 12, 26, 12, 26]).sheet_state = "hidden"
    classeur.save(chemin)


def ecrire_compte_rendu(chemin, sujets, bilan, source, maximum=MAX_LIGNES_WORD):
    from docx import Document
    from docx.enum.section import WD_ORIENT
    from docx.oxml import OxmlElement
    from docx.shared import Cm, Pt

    doc = Document()
    section = doc.sections[0]
    section.orientation = WD_ORIENT.LANDSCAPE
    section.page_width, section.page_height = Cm(29.7), Cm(21)
    section.left_margin = section.right_margin = Cm(1.8)
    doc.styles["Normal"].font.name, doc.styles["Normal"].font.size = "Calibri", Pt(10)
    doc.add_heading("Synthèse : compte rendu des clashs", 0)
    actifs = [s for s in sujets if s.tri_final != IGNORER and not s.a_part]
    doc.add_paragraph(f"Projet de compte rendu du {dt.date.today():%d/%m/%Y}, à relire avant diffusion. Rapport : {source}.")
    doc.add_paragraph(
        f"{sum(s.tri_final == ARBITRER for s in actifs)} sujet(s) à arbitrer, "
        f"{sum(s.tri_final == RESERVATION for s in actifs)} réservation(s) à prévoir, "
        f"dont {sum(s.etat == NOUVEAU for s in actifs)} nouveau(x).")
    for lot in sorted({s.a_part for s in sujets if s.a_part}):
        n = sum(s.a_part == lot and s.tri_final != IGNORER for s in sujets)
        doc.add_paragraph(f"Les {n} sujet(s) avec le lot {lot} ne sont pas repris ici : ils sont dans l'onglet « Sujets {lot} » du suivi Excel.")

    entetes = ["N°", "Sujet", "Avec", "Niveau", "Repère", "Clashs", "Enfoncement", "État", "Commentaire"]
    largeurs = [1.5, 7.4, 1.8, 2.0, 3.0, 2.2, 2.4, 2.0, 3.8]
    if any(s.trou for s in actifs):
        rang = entetes.index("État")
        entetes.insert(rang, "Trou dans Revit")
        largeurs[1], largeurs[-1] = 5.6, 2.6
        largeurs.insert(rang, 3.0)
    for lot in sorted({l for s in actifs for l in s.lots} - {s.a_part for s in sujets}):
        doc.add_heading(f"Lot {lot}", 1)
        for tri, titre in ((ARBITRER, "À arbitrer"), (RESERVATION, "Réservations à prévoir")):
            du_lot = [s for s in actifs if lot in s.lots and s.tri_final == tri]
            if not du_lot:
                continue
            doc.add_heading(titre, 2)
            t = doc.add_table(rows=1, cols=len(entetes), style="Light Grid Accent 1")
            t.autofit = False
            for colonne, largeur in zip(t.columns, largeurs):
                colonne.width = Cm(largeur)
            for s in [None, *du_lot[:maximum]]:
                if s is None:
                    cellules, valeurs = t.rows[0].cells, entetes
                else:
                    l = ligne_sujet(s)
                    avec = " / ".join(x for x in s.lots if x != lot) or lot
                    cellules = t.add_row().cells
                    nombre = l["Clashs"] if l["Clashs avant"] in (None, l["Clashs"]) else f"{l['Clashs']} (avant {l['Clashs avant']})"
                    valeurs = [l["N°"], l["Sujet"], avec, l["Niveau"], l["Repère"], nombre,
                               f"{s.penetration_mm} mm" if s.penetration_mm else "", l["État"], l["Commentaire"]]
                    if "Trou dans Revit" in entetes:
                        valeurs.insert(entetes.index("Trou dans Revit"), s.trou)
                for cellule, valeur, largeur in zip(cellules, valeurs, largeurs):
                    cellule.text, cellule.width = "" if valeur is None else str(valeur), Cm(largeur)
            for rang, ligne in enumerate(t.rows):  # pas de ligne coupée entre deux pages, en-tête répété
                proprietes = ligne._tr.get_or_add_trPr()
                proprietes.append(OxmlElement("w:cantSplit"))
                if rang == 0:
                    proprietes.append(OxmlElement("w:tblHeader"))
            if len(du_lot) > maximum:
                doc.add_paragraph(f"Et {len(du_lot) - maximum} autre(s) sujet(s), moins enfoncé(s), à lire dans le suivi Excel.")
    ecartes = [s for s in sujets if s.etat == RECLASSE and s.tri_final == IGNORER]
    for titre, lignes in (
            ("Résolus, confirmés par Navisworks", [a.ligne for a in bilan.sortis if a.ligne["État"] == RESOLU]),
            ("Absents du rapport, à confirmer", [a.ligne for a in bilan.sortis if a.ligne["État"] == ABSENT]),
            ("Regroupés avec un autre sujet", [a.ligne for a in bilan.sortis if a.ligne["État"].startswith(FUSIONNE)]),
            ("Écartés par les règles depuis la dernière fois", [ligne_sujet(s) for s in ecartes]),
            ("Non recontrôlés, test absent du rapport ou hors de la zone", [a.ligne for a in bilan.non_controles])):
        if lignes:
            doc.add_heading(titre, 1)
            for l in lignes[:MAX_LIGNES_WORD]:
                suite = f", {l['État'].lower()}" if l["État"].startswith(FUSIONNE) else ""
                doc.add_paragraph(f"{l['N°']} : {l['Sujet']} ({l['Lots']}, {l['Niveau']}){suite}", style="List Bullet")
            if len(lignes) > MAX_LIGNES_WORD:
                doc.add_paragraph(f"Et {len(lignes) - MAX_LIGNES_WORD} autre(s), à lire dans le suivi Excel.")
    doc.save(chemin)


# --------------------------------------------------------------------------- programme

def analyser(rapport, regles, precedent=None, trous=()):
    """Chaîne complète. Renvoie (sujets, bilan, alertes)."""
    clashs, tests, alertes, origine = lire_rapport(rapport, regles)
    # Un clash marqué « résolu » dans Navisworks n'est plus à traiter.
    actifs = [c for c in clashs if c.statut != "resolved"]
    exemplaires = Counter(c.cle for c in clashs)
    resolus = {x for c in clashs if c.statut == "resolved" for x in (exemplaires[c.cle] == 1 and c.cle, c.guid) if x}
    trier(actifs, regles)
    # Le rapport du plugin contient déjà les trous des parois touchées, dans leur état du jour.
    fournis = {t["maquette"] for t in origine.trous}
    listes = origine.trous + [t for t in map(lire_trous, trous) if t["maquette"] not in fournis]
    alertes = comparer_trous(actifs, listes, origine.revit) + alertes
    sujets = regrouper(actifs, regles.get("reglages", {}))
    anciens = []
    if precedent:
        if Path(precedent).suffix.lower() == ".xml":
            anciens = anciens_depuis_sujets(analyser(precedent, regles)[0])
        else:
            anciens = lire_suivi(precedent)
    if not listes and any(a.ligne.get("Trou dans Revit") for a in anciens):
        alertes.append("Le suivi précédent comparait les clashs aux trous de Revit, pas celui-ci : redonne la liste des trous.")
    bilan = comparer(sujets, anciens, tests, resolus, origine)
    doutes = [s.numero for s in sujets if any(c.raison.startswith(ANCIENNE_PLACE) for c in s.clashs)]
    if doutes:
        alertes.append(f"{len(doutes)} sujet(s) viennent peut-être d'un réseau déjà déplacé dans tes copies, à contrôler dans Revit : {', '.join(doutes)}.")
    return sujets, bilan, traversees_ecartees(actifs, regles) + bilan.alertes + alertes


def afficher(sujets, bilan, alertes, maximum=30):
    print(f"{sum(len(s.clashs) for s in sujets)} clashs -> {len(sujets)} sujets")
    for tri in TRIS:
        du_tri = [s for s in sujets if s.tri_final == tri and not s.a_part]
        etats = ", ".join(f"{e} : {n}" for e in ETATS if (n := sum(s.etat == e for s in du_tri)))
        print(f"\n{tri} : {len(du_tri)}" + (f" ({etats})" if etats else ""))
        for s in du_tri[:maximum]:
            avant = s.avant.get("Clashs")
            evolution = f", avant {avant}" if avant not in (None, len(s.clashs)) else ""
            print(f"  {s.numero} | {s.titre} | {' / '.join(s.lots)} | {', '.join(s.niveaux)} | "
                  f"{len(s.clashs)} clash(s){evolution} | {s.penetration_mm or '-'} mm | {s.etat} | {s.raison}" + (f" | {s.trou}" if s.trou else ""))
        if len(du_tri) > maximum:
            print(f"  ... et {len(du_tri) - maximum} autres dans l'Excel")
    for lot in sorted({s.a_part for s in sujets if s.a_part}):
        print(f"\nÀ part, avec {lot} : " + ", ".join(f"{t.lower()} : {sum(s.a_part == lot and s.tri_final == t for s in sujets)}" for t in TRIS))
        for raison, n in Counter(s.raison for s in sujets if s.a_part == lot).most_common():
            print(f"  {n} | {raison}")
    if trous := decompte_trous([s for s in sujets if not s.a_part]):
        print("\nRéservations, trou dans Revit : " + ", ".join(f"{e.lower()} : {n}" for e, n in trous))
    print()
    for titre, n in decompte(bilan):
        print(f"{titre} : {n}")
    for a in (bilan.sortis + bilan.non_controles)[:maximum]:
        print(f"  {a.numero} | {a.ligne.get('Sujet')} | {a.ligne.get('Lots')} | {a.ligne['État']}")
    if alertes:
        print("\nÀ vérifier :")
        for texte in alertes[:maximum]:
            print(f"  - {texte}")
        if len(alertes) > maximum:
            print(f"  ... et {len(alertes) - maximum} autres dans l'onglet Résumé")


def main(argv=None):
    p = argparse.ArgumentParser(description="Regroupe, trie et compare les clashs d'un rapport XML de Navisworks ou du plugin Revit.")
    p.add_argument("rapport", type=Path, help="rapport XML du Clash Detective, ou du plugin Revit « Détecter les clashs »")
    p.add_argument("--precedent", type=Path, help="suivi-clash.xlsx (conseillé) ou rapport XML de la fois précédente")
    p.add_argument("--regles", type=Path, default=REGLES_PAR_DEFAUT, help="fichier de règles .toml")
    p.add_argument("--trous", type=Path, nargs="+", default=[],
                   help="fichiers trous-<maquette>.json du plugin Revit « Lister les trous »")
    p.add_argument("--sortie", type=Path, default=Path("."), help="dossier où écrire les résultats")
    o = p.parse_args(argv)
    for fichier in filter(None, (o.rapport, o.precedent, o.regles, *o.trous)):
        if not fichier.is_file():
            raise SystemExit(f"Fichier introuvable : {fichier}")
    excel, cr = o.sortie / "suivi-clash.xlsx", o.sortie / "compte-rendu-clash.docx"
    if o.precedent and excel.exists() and excel.resolve() == o.precedent.resolve():
        raise SystemExit("Le résultat écraserait le suivi précédent. Choisis un autre dossier avec --sortie.")

    regles = charger_regles(o.regles)
    sujets, bilan, alertes = analyser(o.rapport, regles, o.precedent, o.trous)
    o.sortie.mkdir(parents=True, exist_ok=True)
    ecrire_excel(excel, sujets, bilan, alertes, o.rapport.name)
    ecrire_compte_rendu(cr, sujets, bilan, o.rapport.name, regles.get("reglages", {}).get("lignes_compte_rendu", MAX_LIGNES_WORD))
    afficher(sujets, bilan, alertes)
    print(f"\nÉcrit : {excel}\n        {cr}")


if __name__ == "__main__":
    sys.exit(main())
