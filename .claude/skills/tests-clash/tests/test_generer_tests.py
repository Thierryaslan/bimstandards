import sys
import xml.etree.ElementTree as ET
from pathlib import Path

import pytest

ICI = Path(__file__).parent
sys.path.insert(0, str(ICI.parent / "scripts"))
import generer_tests as g

TYPES = (ICI.parent / "tests-types.toml").read_text(encoding="utf-8")


def config(tmp_path, texte):
    (tmp_path / "c.toml").write_text(texte, encoding="utf-8")
    return g.charger(tmp_path / "c.toml")


def petit(jeux='CVC = "MAQ CVC"\nPLB = "MAQ PLB"', famille="", projet=""):
    return (f"[projet]\n{projet}\n[jeux]\n{jeux}\n[[familles]]\nnom = 'F'\n"
            + (famille or "gauche = ['CVC', 'PLB']\ndroite = ['CVC', 'PLB']"))


def xml(tmp_path, c):
    g.ecrire_xml(tmp_path / "t.xml", c, [t for t in g.lister_tests(c) if t.pret])
    return ET.parse(tmp_path / "t.xml").getroot()


def test_matrice_fournie(tmp_path):
    tests = g.lister_tests(config(tmp_path, TYPES))
    assert len(tests) == 10 + 10 + 5 and all(t.pret for t in tests)
    assert len({t.nom for t in tests}) == 25
    assert len({frozenset((t.gauche, t.droite)) for t in tests}) == 25  # aucune paire en double
    assert [t.priorite for t in tests] == sorted(t.priorite for t in tests)


def test_exemples_commentes_sont_utilisables(tmp_path):
    actif = TYPES[:TYPES.index("# À activer si besoin")] + "\n".join(
        l[2:] for l in TYPES[TYPES.index("# À activer si besoin"):].splitlines()[1:])
    tests = {t.nom: t for t in g.lister_tests(config(tmp_path, actif))}
    assert (tests["CVC vs CVC"].gauche, tests["CVC vs CVC"].droite) == ("CVC", "CVC")
    assert (tests["ELE vs CVC jeu"].type, tests["ELE vs CVC jeu"].tolerance_mm) == ("jeu", 100)


def test_xml_comme_navisworks(tmp_path):
    r = xml(tmp_path, config(tmp_path, petit(projet='dossier = "PRJ/SYN"\ntolerance_mm = 1\nignorer = ["accrochage"]')))
    test, = r.findall("batchtest/clashtests/clashtest")
    assert (r.tag, r.get("units")) == ("exchange", "m")
    assert (test.get("name"), test.get("test_type"), float(test.get("tolerance"))) == ("CVC vs PLB", "hard", 0.001)
    assert [e.tag for e in test] == ["linkage", "left", "right", "rules"]
    assert test.findtext("left/clashselection/locator") == "lcop_selection_set_tree/PRJ/SYN/MAQ CVC"
    assert test.findtext("right/clashselection/locator") == "lcop_selection_set_tree/PRJ/SYN/MAQ PLB"
    assert [x.get("creator") for x in test.iter("rule")] == ["lcop_clash_adapator_for_lcodpclash_ignore_coincident_snap_points"]


def test_jeu_range_ailleurs_et_caracteres_speciaux(tmp_path):
    r = xml(tmp_path, config(tmp_path, petit('CVC = "AUTRE/MAQ CVC"\nPLB = "PLB & <EU>"', projet='dossier = "D"')))
    assert [l.text for l in r.iter("locator")] == ["lcop_selection_set_tree/AUTRE/MAQ CVC", "lcop_selection_set_tree/D/PLB & <EU>"]


def test_jeu_inconnu_met_le_test_en_attente(tmp_path):
    c = config(tmp_path, petit('CVC = "MAQ CVC"\nPLB = "MAQ PLB"\nSTR = ""', "gauche = ['CVC', 'PLB']\ndroite = ['STR', 'PLB']"))
    assert {t.nom: t.manque for t in g.lister_tests(c)} == {"CVC vs STR": ["STR"], "CVC vs PLB": [], "PLB vs STR": ["STR"]}
    assert [t.get("name") for t in xml(tmp_path, c).iter("clashtest")] == ["CVC vs PLB"]


def test_lot_absent_du_projet(tmp_path):
    c = config(tmp_path, petit(famille="gauche = ['CVC', 'SPK']\ndroite = ['PLB']"))
    assert [t.nom for t in g.lister_tests(c)] == ["CVC vs PLB"]
    assert g.lots_absents(c) == ["SPK"]


@pytest.mark.parametrize("texte, mot", [
    (petit(famille="gauche = ['CVC']\ndroite = ['PLB']\ntype = 'mou'"), "mou"),
    (petit(famille="gauche = ['CVC']\ndroite = ['PLB']\ntolerence_mm = 5"), "tolerence_mm"),
    (petit(projet="ignorer = ['tout']"), "tout"),
    (petit() + "\n[[familles]]\nnom = 'G'\ngauche = ['CVC']\ndroite = ['PLB']", "deux fois"),
    (petit() + "\n[lots]\nA = 1", "lots"),
])
def test_erreur_de_saisie_expliquee(tmp_path, texte, mot):
    with pytest.raises(SystemExit, match=mot):
        g.lister_tests(config(tmp_path, texte))


def test_relire_ce_qui_est_ecrit(tmp_path, capsys):
    xml(tmp_path, config(tmp_path, petit(projet='dossier = "D"\nignorer = ["accrochage", "calque"]')))
    g.lire(tmp_path / "t.xml")
    sortie = capsys.readouterr().out
    assert "CVC vs PLB : MAQ CVC / MAQ PLB | hard | 1 mm" in sortie and "  D/MAQ CVC\n  D/MAQ PLB\n" in sortie


def test_lire_un_rapport_en_pieds(tmp_path, capsys):
    (tmp_path / "ft.xml").write_text(
        '<exchange units="ft"><batchtest><clashtests><clashtest name="T" test_type="hard" tolerance="0.0032808399"><left><clashselection>'
        '<locator>lcop_selection_set_tree/A;lcop_selection_set_tree/B</locator></clashselection></left><right/></clashtest>'
        '</clashtests></batchtest></exchange>', encoding="utf-8")
    g.lire(tmp_path / "ft.xml")
    assert "T : A + B / (rien) | hard | 1 mm" in capsys.readouterr().out


def test_excel(tmp_path):
    from openpyxl import load_workbook
    c = config(tmp_path, petit('CVC = "MAQ CVC"\nPLB = "MAQ PLB"\nSTR = ""', "gauche = ['CVC', 'PLB']\ndroite = ['STR', 'PLB']\npriorite = 1"))
    g.ecrire_excel(tmp_path / "m.xlsx", c, g.lister_tests(c))
    w = load_workbook(tmp_path / "m.xlsx")
    assert [r[1] for r in w["Tests"].iter_rows(min_row=2, values_only=True)] == ["CVC vs STR", "CVC vs PLB", "PLB vs STR"]
    assert w["Matrice"]["B5"].value == "P1" and w["Matrice"]["B6"].value == "P1 (attente)"


def test_ajouter_un_lot_sans_reimporter_les_autres(tmp_path, monkeypatch):
    (tmp_path / "c.toml").write_text(petit('CVC = "C"\nPLB = "P"\nSTR = "S"', "gauche = ['CVC', 'PLB']\ndroite = ['STR', 'PLB']"), encoding="utf-8")
    monkeypatch.setattr(sys, "argv", ["x", "--config", str(tmp_path / "c.toml"), "--sortie", str(tmp_path), "--lots", "STR"])
    g.main()
    noms = [t.get("name") for t in ET.parse(tmp_path / "tests-navisworks-STR.xml").iter("clashtest")]
    assert noms == ["CVC vs STR", "PLB vs STR"] and not (tmp_path / "tests-navisworks.xml").exists()
    monkeypatch.setattr(sys, "argv", ["x", "--config", str(tmp_path / "c.toml"), "--sortie", str(tmp_path), "--lots", "SRT"])
    with pytest.raises(SystemExit, match="SRT"):
        g.main()
