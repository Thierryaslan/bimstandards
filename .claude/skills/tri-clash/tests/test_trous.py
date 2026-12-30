"""La liste écrite par le plugin Revit, relue par tri-clash.

exemple-trous.json vient du vrai code du plugin, sur une fausse maquette. Pour le refaire après un changement du plugin :
    cd .claude/plugin-revit/essais && dotnet run -- ../../skills/tri-clash/tests/exemple-trous.json
"""
import json
import math
from pathlib import Path

import fabriquer_exemple as ex
import pytest
import tri_clash as t
from docx import Document
from openpyxl import load_workbook

SKILLS = Path(__file__).parents[2]
ANGLE, DECALAGE = 0.5, (100.0, 200.0, 50.0)  # passage aux coordonnées partagées de la fausse maquette
VOILE = ex.element("STR", "Murs", "Voile 20", 101)  # percé en x 1 à 1,8 / z 2,6 à 3,1 et d'un Ø200 en x 5 / z 3
ENDROITS = {  # position dans la maquette, enfoncement en m -> état attendu
    "loin": ((3.0, 0.1, 1.3), 0.3, "Aucun trou"),
    "bord du trou": ((1.84, 0.1, 2.8), 0.06, "Trop petit ou décalé"),
    "à côté": ((2.15, 0.1, 2.8), 0.3, "Trou à côté"),
    "tête de voile": ((3.0, 0.1, 3.97), 0.05, "Au bord de la paroi"),
    "dans le trou": ((1.4, 0.1, 2.85), 0.2, "Trou présent"),
    "réservation posée": ((7.5, 0.1, 2.5), 0.14, "Réservation posée, pas percée"),
    "réservation à côté": ((7.5, 0.1, 2.2), 0.05, "Trou à côté"),
    "réservation refusée": ((3.9, 0.1, 0.8), 0.2, "Réservation refusée ou supprimée"),
}


@pytest.fixture
def liste(tmp_path):
    chemin = tmp_path / "trous-PRJ_STR.json"
    chemin.write_bytes((Path(__file__).parent / "exemple-trous.json").read_bytes())
    chemin.with_suffix(".csv").write_text("ID paroi;Catégorie", encoding="utf-8-sig")
    return chemin


def partage(p):
    c, s = math.cos(ANGLE), math.sin(ANGLE)
    return (DECALAGE[0] + p[0] * c - p[1] * s, DECALAGE[1] + p[0] * s + p[1] * c, DECALAGE[2] + p[2])


def rapport(tmp_path, repere=partage, voile=VOILE, endroits=ENDROITS, indice="R12"):
    clashs = [ex.xml_clash(i, ex.element("CVC", "Gaines", nom, 500 + i), voile, -enf, repere(p), indice=indice)
              for i, (nom, (p, enf, _)) in enumerate(endroits.items())]
    chemin = tmp_path / "r.xml"
    chemin.write_text(ex.xml_rapport([ex.xml_test("CVC vs STR", clashs)]), encoding="utf-8")
    return chemin


def etats(tmp_path, liste, **k):
    sujets, _, alertes = t.analyser(rapport(tmp_path, **k), t.charger_regles(t.REGLES_PAR_DEFAUT), trous=[liste])
    return {c.a.nom: c.trou for s in sujets for c in s.clashs}, alertes


@pytest.mark.parametrize("repere", [partage, lambda p: p], ids=["partagé", "interne"])
def test_chaque_cas_et_les_deux_systemes_de_coordonnees(tmp_path, liste, repere):
    trouves, alertes = etats(tmp_path, liste, repere=repere)
    assert trouves == {nom: attendu for nom, (*_, attendu) in ENDROITS.items()}
    assert len(alertes) == 1 and "plus ancienne" in alertes[0]  # à cause de « dans le trou »


def test_reservation_posee_detail(tmp_path, liste):
    r = rapport(tmp_path, endroits={n: ENDROITS[n] for n in ENDROITS if "réservation" in n})
    sujets, *_ = t.analyser(r, t.charger_regles(t.REGLES_PAR_DEFAUT), trous=[liste])
    assert {c.a.nom: c.trou_detail for s in sujets for c in s.clashs} == {
        "réservation posée": "Ø140 mm, ID 901", "réservation refusée": "300 x 200 mm, refusée, ID 903",
        "réservation à côté": "réservation Ø140 mm posée mais pas percée, à 23 cm, ID 901"}


def test_liste_de_la_premiere_version_signalee(tmp_path, liste):
    donnees = json.loads(liste.read_text(encoding="utf-8"))
    del donnees["reservations"]
    liste.write_text(json.dumps(donnees), encoding="utf-8")
    trouves, alertes = etats(tmp_path, liste, endroits={"réservation posée": ENDROITS["réservation posée"]})
    assert trouves == {"réservation posée": "Aucun trou"} and len(alertes) == 1 and "première version" in alertes[0]


def test_reseau_dans_son_objet_de_reservation(tmp_path):
    chemin = tmp_path / "r.xml"
    objet = ex.element("STR", "Modèles génériques", "RSV_ROND", 901)
    chemin.write_text(ex.xml_rapport([ex.xml_test("T", [
        ex.xml_clash(1, ex.GAINE, objet, -0.1), ex.xml_clash(2, ex.GAINE, VOILE, -0.3)])]), encoding="utf-8")
    sujets, _, alertes = t.analyser(chemin, t.charger_regles(t.REGLES_PAR_DEFAUT))
    assert sorted(s.tri for s in sujets) == [t.RESERVATION, t.IGNORER] and alertes == []


def test_autre_indice_signale(tmp_path, liste):
    _, alertes = etats(tmp_path, liste, indice="R11", endroits={"loin": ENDROITS["loin"]})
    assert len(alertes) == 1 and "PRJ_STR_R11.nwc" in alertes[0] and "PRJ_STR_R12" in alertes[0]


def test_coordonnees_sans_rapport(tmp_path, liste):
    trouves, alertes = etats(tmp_path, liste, repere=lambda p: (p[0] + 900, p[1], p[2]))
    assert set(trouves.values()) == {""} and "ne se correspondent pas" in alertes[0]


def test_paroi_illisible_ou_absente_n_est_jamais_dite_sans_trou(tmp_path, liste):
    chemin = tmp_path / "r.xml"
    p = partage((3, 0.1, 1.3))
    chemin.write_text(ex.xml_rapport([ex.xml_test("T", [
        ex.xml_clash(i, ex.element("CVC", "Gaines", str(mur), 500 + i), ex.element("STR", "Murs", "Voile", mur), -0.3, p)
        for i, mur in enumerate((101, 103, 999))])]), encoding="utf-8")
    sujets, _, alertes = t.analyser(chemin, t.charger_regles(t.REGLES_PAR_DEFAUT), trous=[liste])
    trouves = {c.a.nom: (c.trou, c.trou_detail) for s in sujets for c in s.clashs}
    assert trouves == {"101": ("Aucun trou", ""), "103": ("Non contrôlé", "paroi courbe"),
                       "999": ("Non contrôlé", "paroi absente de la liste")}
    assert any("999" in a for a in alertes)


def test_poutre_pas_comparee(tmp_path, liste):
    chemin = tmp_path / "r.xml"
    chemin.write_text(ex.xml_rapport([ex.xml_test("T", [
        ex.xml_clash(1, ex.GAINE, VOILE, -0.3, partage((3, 0.1, 1.3)), indice="R12"),
        ex.xml_clash(2, ex.TUBE_EU, ex.poutre(1), -0.1, partage((3, 0.1, 1.3)), indice="R12")])]), encoding="utf-8")
    sujets, _, alertes = t.analyser(chemin, t.charger_regles(t.REGLES_PAR_DEFAUT), trous=[liste])
    assert {s.trou for s in sujets if s.tri == t.ARBITRER} == {""} and alertes == []


def test_point_au_milieu_d_un_mur_coupe_par_une_dalle():
    bas, haut = ([[0, 0, z], [6, 0, z], [6, 0, z + 3], [0, 0, z + 3]] for z in (0, 3.2))
    assert t.etat_du_trou((3, 0, 1.5), 0.2, {"bords": [bas, haut], "trous": []})[0] == t.TROU_ABSENT


def test_trou_dans_une_dalle(tmp_path, liste):
    dalle = ex.element("STR", "Sols", "Dalle 25", 201)  # trémie en x 2 à 2,4 / y 2 à 3,2
    trouves, _ = etats(tmp_path, liste, voile=dalle, endroits={"à travers": ((2.42, 2.5, 4.1), 0.05, ""), "plein": ((7, 1, 4.1), 0.1, "")})
    assert trouves == {"à travers": "Trop petit ou décalé", "plein": "Aucun trou"}


def test_excel_et_compte_rendu(tmp_path, liste):
    r = rapport(tmp_path, endroits={n: ENDROITS[n] for n in ("loin", "bord du trou")})
    t.main([str(r), "--trous", str(liste), "--sortie", str(tmp_path / "a")])
    f = load_workbook(tmp_path / "a/suivi-clash.xlsx")
    lignes = list(f["Sujets"].iter_rows(values_only=True))
    trous = [l[lignes[0].index("Trou dans Revit")] for l in lignes[1:]]
    assert "Trop petit ou décalé : trou 800 x 500 mm, à 4 cm" in trous and "Aucun trou" in trous
    assert any(c.value == "Réservations : trou dans Revit" for c in f["Résumé"]["A"])
    mots = [c.text for table in Document(tmp_path / "a/compte-rendu-clash.docx").tables for c in table.rows[0].cells]
    assert "Trou dans Revit" in mots

    # La fois suivante, sans la liste : colonne masquée, et on le dit. Le suivi, lui, ne bouge pas.
    sujets, _, alertes = t.analyser(r, t.charger_regles(t.REGLES_PAR_DEFAUT), tmp_path / "a/suivi-clash.xlsx")
    assert {s.etat for s in sujets} == {t.PERSISTANT} and any("redonne la liste des trous" in a for a in alertes)
    t.main([str(r), "--precedent", str(tmp_path / "a/suivi-clash.xlsx"), "--sortie", str(tmp_path / "b")])
    f = load_workbook(tmp_path / "b/suivi-clash.xlsx")["Sujets"]
    masquees = [c.value for c in f[1] if f.column_dimensions[c.column_letter].hidden]
    assert masquees == ["Trou dans Revit"]


def test_sujet_avec_plusieurs_cas_le_plus_genant_d_abord(tmp_path, liste):
    r = rapport(tmp_path, endroits={n: ENDROITS[n] for n in ("dans le trou", "bord du trou")})
    (sujet,), *_ = t.analyser(r, t.charger_regles(t.REGLES_PAR_DEFAUT), trous=[liste])
    assert sujet.trou == "Trop petit ou décalé (1), Trou présent (1)" and sujet.etat_trou == t.TROU_FAUX


def test_mauvais_fichier_explique(tmp_path, liste):
    with pytest.raises(SystemExit, match="pas le .csv|illisible"):
        t.lire_trous(liste.with_suffix(".csv"))
    autre = tmp_path / "x.json"
    autre.write_text(json.dumps({"a": 1}))
    with pytest.raises(SystemExit, match="Lister les trous"):
        t.lire_trous(autre)


def test_skills_acceptes_par_claude():
    """Claude refuse un skill qui contient un zip. Le plugin Revit reste donc hors du skill."""
    sortes = {f.suffix for f in SKILLS.rglob("*") if f.is_file() and not {"__pycache__", ".pytest_cache"} & set(f.parts)}
    assert sortes <= {".md", ".py", ".toml", ".xml", ".json"}
