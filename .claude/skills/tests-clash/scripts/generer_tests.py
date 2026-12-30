#!/usr/bin/env python3
"""Fabrique les tests de clash d'un projet : un XML à importer dans Navisworks Manage et une matrice Excel.

    python generer_tests.py --config tests-projet.toml --sortie dossier
    python generer_tests.py --config tests-projet.toml --sortie dossier --lots STR ARC   (seulement les tests de ces lots)
    python generer_tests.py --lire export.xml        (montre les tests et les jeux d'un XML de Navisworks)
"""
import argparse
import sys
import tomllib
import xml.etree.ElementTree as ET
from dataclasses import dataclass
from pathlib import Path

RACINE = "lcop_selection_set_tree"
SCHEMA = "http://download.autodesk.com/us/navisworks/schemas/nw-exchange-12.0.xsd"
TYPES = {"dur": "hard", "jeu": "clearance", "doublons": "duplicate"}
SUFFIXES = {"dur": "", "jeu": " jeu", "doublons": " doublons"}
MEME_LOT = "meme lot"
# Noms et codes repris d'un export réel de Navisworks en français.
IGNORER = {
    "calque": ("Eléments dans le même calque", "ignore_same_layer"),
    "groupe": ("Eléments dans le/la même groupe/bloc/cellule", "ignore_same_group"),
    "accrochage": ("Eléments avec des points d'accrochage coïncidents", "ignore_coincident_snap_points"),
}
CODE_REGLE = "lcop_clash_adapator_for_lcodpclash_"  # « adapator » : l'orthographe de Navisworks
CHAMPS_FAMILLE = {"nom", "priorite", "gauche", "droite", "type", "tolerance_mm", "cherche"}


@dataclass
class Test:
    nom: str
    famille: str
    priorite: int
    gauche: str
    droite: str
    type: str
    tolerance_mm: float
    cherche: str
    manque: list  # lots sans jeu : le test est en attente

    @property
    def pret(self):
        return not self.manque


def charger(chemin):
    with open(chemin, "rb") as f:
        config = tomllib.load(f)
    inconnues = set(config) - {"projet", "jeux", "familles"}
    if inconnues:
        raise SystemExit(f"Partie inconnue dans {chemin} : {', '.join(sorted(inconnues))}.")
    if not config.get("jeux") or not config.get("familles"):
        raise SystemExit(f"{chemin} doit contenir [jeux] et au moins une partie [[familles]].")
    for regle in config.get("projet", {}).get("ignorer", []):
        if regle not in IGNORER:
            raise SystemExit(f"Règle « ignorer » inconnue : {regle}. Choix : {', '.join(IGNORER)}.")
    return config


def lister_tests(config):
    jeux = config["jeux"]
    defaut = config.get("projet", {}).get("tolerance_mm", 1)
    tests, noms = [], set()
    for f in config["familles"]:
        inconnus = set(f) - CHAMPS_FAMILLE
        if inconnus:
            raise SystemExit(f"Famille « {f.get('nom')} » : champ inconnu {', '.join(sorted(inconnus))}.")
        type_ = f.get("type", "dur")
        if type_ not in TYPES:
            raise SystemExit(f"Famille « {f['nom']} » : type inconnu {type_}. Choix : {', '.join(TYPES)}.")
        faits = set()
        for g in f["gauche"]:
            for d in f["droite"]:
                interne = d == MEME_LOT
                d = g if interne else d
                if g not in jeux or d not in jeux:  # lot absent du projet : voir lots_absents
                    continue
                if (g == d and not interne) or frozenset((g, d)) in faits:  # CVC/PLB et PLB/CVC : un seul test
                    continue
                faits.add(frozenset((g, d)))
                nom = f"{g} vs {d}{SUFFIXES[type_]}"
                if nom in noms:
                    raise SystemExit(f"Le test « {nom} » est défini deux fois. Navisworks a besoin de noms différents.")
                noms.add(nom)
                tests.append(Test(nom, f["nom"], f.get("priorite", 9), g, d, type_, f.get("tolerance_mm", defaut),
                                  f.get("cherche", ""), [x for x in dict.fromkeys((g, d)) if not jeux[x]]))
    return sorted(tests, key=lambda t: t.priorite)


def lots_absents(config):
    cites = [l for f in config["familles"] for l in (*f["gauche"], *f["droite"]) if l != MEME_LOT]
    return [l for l in dict.fromkeys(cites) if l not in config["jeux"]]


def chemin_jeu(config, lot):
    jeu, dossier = config["jeux"][lot], config.get("projet", {}).get("dossier", "").strip("/")
    return "/".join(x for x in (RACINE, "" if "/" in jeu else dossier, jeu.strip("/")) if x)


def ecrire_xml(chemin, config, tests):
    XSI = "http://www.w3.org/2001/XMLSchema-instance"
    ET.register_namespace("xsi", XSI)
    racine = ET.Element("exchange", {f"{{{XSI}}}noNamespaceSchemaLocation": SCHEMA, "units": "m",
                                     "filename": "", "filepath": ""})
    lot = ET.SubElement(racine, "batchtest", name="Tests types", internal_name="Tests types", units="m")
    liste = ET.SubElement(lot, "clashtests")
    for t in tests:
        test = ET.SubElement(liste, "clashtest", name=t.nom, test_type=TYPES[t.type], status="new",
                             tolerance=f"{t.tolerance_mm / 1000:.10f}", merge_composites="1")
        ET.SubElement(test, "linkage", mode="none")
        for cote, l in (("left", t.gauche), ("right", t.droite)):
            selection = ET.SubElement(ET.SubElement(test, cote), "clashselection", selfintersect="0", primtypes="1")
            ET.SubElement(selection, "locator").text = chemin_jeu(config, l)
        regles = ET.SubElement(test, "rules")
        for r in config.get("projet", {}).get("ignorer", []):
            nom, code = IGNORER[r]
            ET.SubElement(ET.SubElement(regles, "rule", name=nom, enabled="1", creator=CODE_REGLE + code), "ruleparams")
    ET.SubElement(lot, "selectionsets")
    ET.indent(racine)
    Path(chemin).write_text('<?xml version="1.0" encoding="UTF-8" ?>\n\n' + ET.tostring(racine, encoding="unicode") + "\n",
                            encoding="utf-8")


def ecrire_excel(chemin, config, tests):
    from openpyxl import Workbook
    from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
    from openpyxl.utils import get_column_letter
    from openpyxl.worksheet.properties import PageSetupProperties

    plein = lambda c: PatternFill("solid", fgColor=c)
    couleurs = {1: "F4B6B6", 2: "FBD9A5", 3: "FFF2B3"}
    fin = Side(style="thin", color="BFC7CC")
    cadre = Border(left=fin, right=fin, top=fin, bottom=fin)
    blanc = Font(bold=True, color="FFFFFF")
    classeur = Workbook()

    f = classeur.active
    f.title = "Matrice"
    f["A1"], f["A1"].font = "Matrice des tests de clash", Font(bold=True, size=14)
    lots = [l for l in config["jeux"] if any(l in (t.gauche, t.droite) for t in tests)]
    for i, l in enumerate(lots):
        for case in (f.cell(3, i + 2, l), f.cell(i + 4, 1, l)):
            case.font, case.fill, case.alignment, case.border = blanc, plein("1F3A4D"), Alignment(horizontal="center", vertical="center"), cadre
    for i, a in enumerate(lots):
        for j, b in enumerate(lots):
            case = f.cell(i + 4, j + 2)
            case.border, case.alignment = cadre, Alignment(horizontal="center", vertical="center", wrap_text=True)
            ici = [t for t in tests if {t.gauche, t.droite} == {a, b}]
            if j > i or not ici:  # la matrice est symétrique : une moitié suffit
                case.fill = plein("EEF1F3") if j >= i else PatternFill()
                continue
            case.value = "\n".join(f"P{t.priorite}{SUFFIXES[t.type]}" + ("" if t.pret else " (attente)") for t in ici)
            case.fill = plein(couleurs.get(ici[0].priorite, "DCE6EC") if any(t.pret for t in ici) else "E3E3E3")
    f.column_dimensions["A"].width = 12
    for i in range(len(lots)):
        f.column_dimensions[get_column_letter(i + 2)].width = 14
        f.row_dimensions[i + 4].height = 26
    bas = len(lots) + 5
    f.cell(bas, 1, "P1, P2, P3 : ordre de traitement. En gris « (attente) » : il manque le jeu d'un des deux lots.")

    f = classeur.create_sheet("Tests")
    colonnes = [("Priorité", 9), ("Test", 22), ("Famille", 26), ("Côté gauche", 30), ("Côté droit", 30), ("Type", 10),
                ("Tolérance (mm)", 11), ("Ce qu'on cherche", 62), ("État", 30)]
    f.append([c for c, _ in colonnes])
    for t in tests:
        jeu = lambda l: chemin_jeu(config, l).removeprefix(RACINE + "/") if config["jeux"][l] else ""
        f.append([t.priorite, t.nom, t.famille, jeu(t.gauche), jeu(t.droite), t.type, t.tolerance_mm, t.cherche,
                  "Prêt à importer" if t.pret else f"En attente : jeu {' et '.join(t.manque)} à indiquer"])
    for i, (_, largeur) in enumerate(colonnes, 1):
        f.column_dimensions[get_column_letter(i)].width = largeur
        f.cell(1, i).font, f.cell(1, i).fill = blanc, plein("1F3A4D")
    for rang in f.iter_rows():
        for case in rang:
            case.alignment = Alignment(vertical="top", wrap_text=True, horizontal="center" if case.column in (1, 7) else None)
            if case.row > 1 and not tests[case.row - 2].pret:
                case.fill = plein("E3E3E3")
    f.freeze_panes = "A2"
    f.auto_filter.ref = f.dimensions
    for f in classeur:
        f.page_setup.orientation, f.page_setup.paperSize, f.page_setup.fitToHeight = "landscape", 9, 0
        f.sheet_properties.pageSetUpPr = PageSetupProperties(fitToPage=True)
    classeur.save(chemin)


METRES = {"m": 1, "mm": 0.001, "cm": 0.01, "ft": 0.3048, "in": 0.0254}


def lire(chemin):
    """Montre les tests d'un XML de Navisworks, rapport ou export de tests, pour reprendre les noms de jeux exacts."""
    racine = ET.parse(chemin).getroot()
    tests = list(racine.iter("clashtest"))
    if not tests:
        raise SystemExit(f"Aucun test de clash dans {chemin}.")
    unite = METRES.get(racine.get("units", "m"), 1)
    jeux = {}
    for t in tests:
        cotes = []
        for cote in ("left", "right"):
            chemins = [c for l in t.findall(f"{cote}//locator") for c in (l.text or "").split(";") if c]
            jeux.update(dict.fromkeys(c.removeprefix(RACINE + "/") for c in chemins if c.startswith(RACINE + "/")))
            cotes.append(" + ".join(c.rsplit("/", 1)[-1] for c in chemins) or "(rien)")
        regles = [r.get("name") for r in t.iter("rule") if r.get("enabled") == "1"]
        print(f"{t.get('name')} : {cotes[0]} / {cotes[1]} | {t.get('test_type')} | "
              f"{float(t.get('tolerance', 0)) * unite * 1000:g} mm | ignore : {', '.join(regles) or 'rien'}")
    print("\nJeux utilisés :")
    for j in jeux:
        print(f"  {j}")
    recherches = [s.get("name") for s in racine.iter("selectionset") if s.find("findspec") is not None]
    if recherches:
        print(f"\nJeux de recherche définis dans le fichier : {', '.join(recherches)}")


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("--config", default=Path(__file__).parent.parent / "tests-types.toml", type=Path)
    a.add_argument("--sortie", default=Path("."), type=Path)
    a.add_argument("--lots", nargs="+", metavar="LOT", help="n'écrire dans le XML que les tests qui touchent ces lots")
    a.add_argument("--lire", type=Path, metavar="XML")
    o = a.parse_args()
    if o.lire:
        return lire(o.lire)
    config = charger(o.config)
    tests = lister_tests(config)
    prets = [t for t in tests if t.pret]
    nom_xml = "tests-navisworks.xml"
    if o.lots:
        if inconnus := [l for l in o.lots if l not in config["jeux"]]:
            raise SystemExit(f"Lot absent de [jeux] : {', '.join(inconnus)}.")
        prets = [t for t in prets if {t.gauche, t.droite} & set(o.lots)]
        nom_xml = f"tests-navisworks-{'-'.join(o.lots)}.xml"
    if not prets:
        raise SystemExit("Aucun test prêt : indique au moins deux jeux dans [jeux].")
    o.sortie.mkdir(parents=True, exist_ok=True)
    ecrire_xml(o.sortie / nom_xml, config, prets)
    ecrire_excel(o.sortie / "matrice-tests.xlsx", config, tests)
    print(f"{len(prets)} tests dans le fichier à importer, {sum(not t.pret for t in tests)} en attente")
    for t in (prets if o.lots else tests):
        print(f"  P{t.priorite} | {t.nom} | {t.type} {t.tolerance_mm:g} mm | " + ("prêt" if t.pret else f"en attente du jeu {', '.join(t.manque)}"))
    if absents := lots_absents(config):
        print(f"\nLots sans ligne dans [jeux], donc sans test : {', '.join(absents)}")
    print("\nJeux attendus dans Navisworks, au caractère près :")
    for l in dict.fromkeys(x for t in prets for x in (t.gauche, t.droite)):
        print(f"  {l} : {chemin_jeu(config, l).removeprefix(RACINE + '/')}")
    print(f"\nÉcrit : {o.sortie / nom_xml}\n        {o.sortie / 'matrice-tests.xlsx'}")


if __name__ == "__main__":
    sys.exit(main())
