import csv
import importlib.util
import json
import math
from pathlib import Path

import faux_revit as fr
import pytest

SCRIPT = (Path(__file__).resolve().parent.parent / "pyrevit/Synthese.extension/Synthese.tab/Reservations.panel"
          / "ListerTrous.pushbutton/script.py")
spec = importlib.util.spec_from_file_location("lister_trous", SCRIPT)
lt = importlib.util.module_from_spec(spec)
spec.loader.exec_module(lt)


def lister(tmp_path, doc):
    chemin = tmp_path / "trous.json"
    sortie, messages = fr.installer(doc, chemin=str(chemin))
    lt.main()
    assert messages == []
    return json.loads(chemin.read_text(encoding="utf-8")), sortie


def resume(paroi):
    return [(t["forme"], t["largeur_mm"], t["hauteur_mm"], t["traversant"]) for t in paroi["trous"]]


def test_trous_d_un_voile_et_d_une_dalle(tmp_path):
    donnees, sortie = lister(tmp_path, fr.maquette_exemple())
    parois = donnees["parois"]
    assert donnees["maquette"] == "PRJ_STR_R12" and donnees["revit"] == "2024"
    assert resume(parois["101"]) == [("rectangulaire", 800, 500, True), ("rond", 200, 200, True), ("rectangulaire", 300, 300, False)]
    assert resume(parois["201"]) == [("rectangulaire", 1200, 400, True)]
    assert parois["102"]["trous"] == [] and len(parois["102"]["bords"]) == 1
    assert "4 trous dans 5 parois" in sortie.textes[0]


def test_paroi_courbe_ou_illisible_signalee_et_mur_rideau_laisse_de_cote(tmp_path):
    parois = lister(tmp_path, fr.maquette_exemple())[0]["parois"]
    assert parois["103"]["non_lu"] == "paroi courbe" and "géométrie" in parois["104"]["non_lu"]
    assert "105" not in parois


def test_coordonnees_partagees(tmp_path):
    reperes = lister(tmp_path, fr.maquette_exemple(math.radians(30), (100, 200, 50)))[0]["reperes"]
    x, y, z = lt.changer_repere((1, 0, 2), reperes["partage"])
    assert (x, y, z) == pytest.approx((100 + math.cos(math.radians(30)), 200.5, 52))


def test_tableau_pour_excel(tmp_path):
    lister(tmp_path, fr.maquette_exemple(decalage=(0, 0, 50)))
    with open(tmp_path / "trous.csv", encoding="utf-8-sig", newline="") as f:
        lignes = list(csv.DictReader(f, delimiter=";"))
    assert len(lignes) == 4
    assert lignes[0]["Bas du trou / niveau (m)"] == "2,60" and lignes[0]["Z centre (m)"] == "52,850"
    assert lignes[3]["Bas du trou / niveau (m)"] == ""  # dalle sans niveau


def test_selection_affichee_sans_fichier(tmp_path):
    doc = fr.maquette_exemple()
    sortie, messages = fr.installer(doc, selection=doc.elements["OST_Walls"][:1], chemin=str(tmp_path / "x.json"))
    lt.main()
    assert [l[:2] for l in sortie.tables[0]] == [["rectangulaire", "800 x 500"], ["rond", "Ø200"], ["rectangulaire", "300 x 300"]]
    assert list(tmp_path.iterdir()) == [] and messages == []


def test_enregistrement_annule_ou_maquette_vide(tmp_path):
    fr.installer(fr.maquette_exemple(), chemin=None)
    lt.main()
    _, messages = fr.installer(fr.Maquette("vide", {}))
    lt.main()
    assert "Aucun mur" in messages[0]


def test_fichier_ouvert_dans_excel(tmp_path):
    (tmp_path / "trous.csv").mkdir()  # impossible à écrire
    _, messages = fr.installer(fr.maquette_exemple(), chemin=str(tmp_path / "trous.json"))
    lt.main()
    assert "ferme-le" in messages[0]


def test_mur_en_biais_et_dalle_en_pente():
    c = math.cos(math.radians(35)), math.sin(math.radians(35))
    mur = fr.plaque(fr.rectangle(0, 0, 6, 3), [fr.rectangle(2, 1, 0.6, 0.3)],
                    placer=lambda u, v, w: (u * c[0] - w * c[1], u * c[1] + w * c[0], v))
    p = math.cos(math.radians(3)), math.sin(math.radians(3))
    dalle = fr.plaque(fr.rectangle(0, 0, 6, 5), [fr.cercle(2, 1, 0.15)],
                      placer=lambda u, v, w: (u * p[0] - w * p[1], v, u * p[1] + w * p[0]))
    for solide, attendu in ((mur, ("rectangulaire", 600, 300, True)), (dalle, ("rond", 300, 300, True))):
        fr.installer(None)
        from pyrevit import DB
        faces, _, _ = lt.lire_faces(DB, fr.Element(1, "x", "Murs", [solide]), None)
        assert resume(lt.decrire_paroi(faces)) == [attendu]


def test_lecture_seule():
    code = SCRIPT.read_text(encoding="utf-8")
    assert "Transaction" not in code and ".Set(" not in code and ".Delete(" not in code


def test_bouton_visible_dans_pyrevit():
    yaml = (SCRIPT.parent / "bundle.yaml").read_text(encoding="utf-8")
    assert yaml.startswith('title: "Lister\\nles trous"') and "tooltip:" in yaml
