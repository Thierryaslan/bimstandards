#!/usr/bin/env python3
"""Fabrique deux rapports XML fictifs (semaine 1 et semaine 2) au format du Clash Detective."""
import sys
from pathlib import Path
from xml.sax.saxutils import escape, quoteattr

FICHIERS = {"STR": "PRJ_STR_{i}.nwc", "ARC": "PRJ_ARC_{i}.nwc", "CVC": "PRJ_CVC_{i}.nwc",
            "PLB": "PRJ_PLB_{i}.nwc", "ELE": "PRJ_ELE_{i}.nwc"}


def element(lot, categorie, nom, ident):
    return dict(lot=lot, categorie=categorie, nom=nom, id=ident)


def xml_element(e, niveau, indice, avec_id=True):
    noeuds = ["Fichier", FICHIERS.get(e["lot"], e["lot"]).format(i=indice), niveau, e["categorie"], e["nom"], "Solide"]
    ident = f"<objectattribute><name>ID d'élément</name><value>{e['id']}</value></objectattribute>" if avec_id else ""
    return (f"<clashobject>{ident}<layer>{escape(niveau)}</layer><pathlink>"
            + "".join(f"<node>{escape(n)}</node>" for n in noeuds) + "</pathlink><smarttags>"
            f"<smarttag><name>Nom de l'élément</name><value>{escape(e['nom'])}</value></smarttag>"
            "</smarttags></clashobject>")


def xml_clash(n, a, b, d, point=(0, 0, 0), niveau="R+1", grille="B-2", statut="active", guid=None, indice="A", avec_id=True):
    return (f'<clashresult name="Clash{n}" guid="{guid or f"guid-{a["id"]}-{b["id"]}"}" status="{statut}" distance="{d}">'
            f"<description>Dur</description><resultstatus>Actif</resultstatus>"
            '<clashpoint><pos3f x="{}" y="{}" z="{}"/></clashpoint>'.format(*point)
            + f"<gridlocation>{grille} : {escape(niveau)}</gridlocation><clashobjects>"
            + xml_element(a, niveau, indice, avec_id) + xml_element(b, niveau, indice, avec_id)
            + "</clashobjects></clashresult>")


def xml_test(nom, clashs, type_test="hard", gauche="", droite=""):
    """gauche et droite : jeux de sélection du test, séparés par des points-virgules."""
    cotes = "".join(f'<{c}><clashselection selfintersect="0" primtypes="1"><locator>{escape(l)}</locator>'
                    f"</clashselection></{c}>" for c, l in (("left", gauche), ("right", droite)) if l)
    return (f'<clashtest name={quoteattr(nom)} test_type="{type_test}" status="ok" tolerance="0.001">{cotes}'
            f'<summary total="{len(clashs)}"/><clashresults>{"".join(clashs)}</clashresults></clashtest>')


def xml_rapport(tests, unite="m"):
    return (f'<?xml version="1.0" encoding="UTF-8"?>\n<exchange units="{unite}" filename="PRJ_SYNTHESE.nwf">'
            f'<batchtest name="Rapport" units="{unite}"><clashtests>{"".join(tests)}</clashtests></batchtest></exchange>')


GAINE = element("CVC", "Gaines", "Gaine rectangulaire 600x300 Soufflage", 501)
COUDE = element("CVC", "Raccords de gaine", "Coude rectangulaire 600x300", 502)
TUBE_EU = element("PLB", "Canalisations", "Tube PVC EU DN100", 601)
TUBE_EF = element("PLB", "Canalisations", "Tube cuivre EF DN32", 602)
CDC = element("ELE", "Chemins de câbles", "Chemin de câbles 300 CFO", 701)
CALO = element("CVC", "Isolations des gaines", "Laine minérale 25 mm", 503)
VOILE = element("STR", "Murs", "Voile béton 20 cm", 101)
DALLE = element("STR", "Sols", "Dalle béton 22 cm", 102)
CLOISON = element("ARC", "Murs", "Cloison 72/48", 201)
CLOISON_CF = element("ARC", "Murs", "Cloison 98/48 EI60", 202)


def poutre(i):
    return element("STR", "Ossature", "Poutre BA 30x50", 110 + i)


def semaine1():
    cvc_str = [xml_clash(i, GAINE, poutre(i), -0.18 - i / 1000, (3.0 * i, 4, 5.8), "R+2", f"B-{i + 1}") for i in range(12)]
    cvc_str.append(xml_clash(12, COUDE, poutre(11), -0.09, (33.2, 4.1, 5.8), "R+2", "B-12"))
    cvc_str.append(xml_clash(13, GAINE, VOILE, -0.2, (36, 4, 5.8), "R+2", "B-13"))
    plb_str = [xml_clash(1, TUBE_EU, VOILE, -0.1, (10, 2, 3), "R+1", "C-4"),
               xml_clash(2, TUBE_EF, DALLE, -0.032, (12, 2, 3), "R+1", "C-4"),
               xml_clash(3, TUBE_EF, poutre(20), -0.003, (12, 5, 2.8), "R+1", "C-5")]
    cvc_arc = [xml_clash(i, element("CVC", "Isolations des gaines", "Laine minérale 25 mm", 520 + i), CLOISON,
                         -0.025, (2.0 * i, 9, 2.5), "RDC", f"D-{i + 1}") for i in range(8)]
    cvc_arc.append(xml_clash(9, CALO, CLOISON_CF, -0.025, (20, 9, 2.5), "RDC", "D-9"))
    reseaux = [xml_clash(1, CDC, TUBE_EF, -0.02, (14, 6, 2.6), "R+1", "C-6"),
               xml_clash(2, CDC, GAINE, -0.06, (15, 6, 2.6), "R+1", "C-6", statut="approved")]
    return xml_rapport([xml_test("CVC / STR", cvc_str), xml_test("PLB / STR", plb_str),
                        xml_test("CVC / ARC", cvc_arc), xml_test("Réseaux / Réseaux", reseaux)])


def semaine2():
    """La gaine a été remontée sauf sous 2 poutres, le voile est réservé, le test CVC / ARC n'a pas été relancé."""
    k = dict(indice="B")
    cvc_str = [xml_clash(i, GAINE, poutre(i), -0.12, (3.0 * i, 4, 5.9), "R+2", f"B-{i + 1}", **k) for i in (3, 4)]
    cvc_str.append(xml_clash(13, GAINE, VOILE, -0.2, (36, 4, 5.8), "R+2", "B-13", **k))
    plb_str = [xml_clash(2, TUBE_EF, DALLE, -0.032, (12, 2, 3), "R+1", "C-4", **k),
               xml_clash(3, TUBE_EF, poutre(20), -0.003, (12, 5, 2.8), "R+1", "C-5", **k)]
    reseaux = [xml_clash(1, CDC, TUBE_EF, -0.02, (14, 6, 2.6), "R+1", "C-6", statut="resolved", **k),
               xml_clash(3, CDC, TUBE_EU, -0.05, (18, 6, 2.6), "R+1", "C-7", statut="new", **k)]
    return xml_rapport([xml_test("CVC / STR", cvc_str), xml_test("PLB / STR", plb_str),
                        xml_test("Réseaux / Réseaux", reseaux)])


if __name__ == "__main__":
    dossier = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).parent
    (dossier / "semaine-1.xml").write_text(semaine1(), encoding="utf-8")
    (dossier / "semaine-2.xml").write_text(semaine2(), encoding="utf-8")
