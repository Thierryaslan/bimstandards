"""Le rapport écrit par le plugin Revit « Détecter les clashs », lu par tri-clash.

exemple-clashs-revit.xml vient du vrai code du plugin, sur une fausse maquette de synthèse. Pour le refaire après un changement :
    cd .claude/plugin-revit/essais && dotnet run -- ../../skills/tri-clash/tests/exemple-trous.json \
        ../../skills/tri-clash/tests/exemple-clashs-revit.xml
"""
import re
import sys
from pathlib import Path

import pytest
from openpyxl import load_workbook

sys.path.insert(0, str(Path(__file__).parents[1] / "scripts"))
import tri_clash as t  # noqa: E402

EXEMPLE = Path(__file__).parent / "exemple-clashs-revit.xml"
REGLES = t.charger_regles(t.REGLES_PAR_DEFAUT)


def variante(dossier, nom, *remplacements):
    texte = EXEMPLE.read_text(encoding="utf-8")
    for avant, apres in remplacements:
        assert re.search(avant, texte), avant
        texte = re.sub(avant, apres, texte)
    chemin = dossier / nom
    chemin.write_text(texte, encoding="utf-8")
    return chemin


def suivi(dossier, rapport=EXEMPLE):
    sujets, bilan, alertes = t.analyser(rapport, REGLES)
    t.ecrire_excel(dossier / "suivi.xlsx", sujets, bilan, alertes, "essai")
    return dossier / "suivi.xlsx"


def par_id(sujets):
    return {s.elements[0][0].id: s for s in sujets}


def test_tri_d_apres_la_vraie_traversee():
    sujets = par_id(t.analyser(EXEMPLE, REGLES)[0])
    assert {i: s.tri for i, s in sujets.items()} == {
        "701": t.RESERVATION, "703": t.RESERVATION, "704": t.RESERVATION,  # voile, voile, dalle
        "702": t.ARBITRER, "705": t.ARBITRER, "709": t.ARBITRER}           # poutre, gaine arrêtée dedans, appareil
    assert "sans la traverser" in sujets["705"].raison
    assert "encastré" in sujets["709"].raison


@pytest.mark.parametrize("etat, tri", [("oui", t.RESERVATION), ("en partie", t.ARBITRER), ("non", t.ARBITRER)])
def test_un_petit_tube_qui_traverse_reste_une_reservation(tmp_path, etat, tri):
    # 12 mm : sans le plugin, ce serait « dépasse peu ».
    r = variante(tmp_path, "r.xml", (r'(name="Conflit4" status="new" distance=")[^"]*', r"\g<1>-0.0120"), ('traverse="oui"', f'traverse="{etat}"'))
    assert par_id(t.analyser(r, REGLES)[0])["703"].tri == tri


def test_trous_et_reservations_dans_le_meme_fichier():
    sujets = par_id(t.analyser(EXEMPLE, REGLES)[0])
    assert sujets["701"].etat_trou == t.TROU_ABSENT
    assert sujets["703"].trou == "Réservation posée, pas percée : 400 x 400 mm, ID 590"


def test_section_et_axe_dans_le_detail(tmp_path):
    rangs = list(load_workbook(suivi(tmp_path))["Détail"].iter_rows(values_only=True))
    lignes = {l["ID 1"]: l for l in (dict(zip(rangs[0], r)) for r in rangs[1:])}
    assert (lignes["701"]["Traverse"], lignes["701"]["Section du réseau (mm)"], lignes["701"]["Axe Z (m)"]) == ("oui", "500 x 300", 51.35)
    assert lignes["704"]["Section du réseau (mm)"] == "Ø80"


def test_le_suivi_navisworks_continue_avec_le_plugin(tmp_path):
    # Navisworks : un GUID par clash, et un autre ID pour une pièce de la même famille.
    navis = variante(tmp_path, "navis.xml", (' source="plugin-revit" version="1"', ""), (r"(?s)<passage.*?</passage>", ""), (r"(?s)<trous>.*?</trous>", ""),
                     (r'(name="Conflit(\d)")', r'\1 guid="g\2"'), ("<value>709</value>", "<value>710</value>"))
    precedent = suivi(tmp_path, navis)
    avant = {str(l[14]): l[0] for l in load_workbook(precedent)["Sujets"].iter_rows(min_row=2, values_only=True)}
    sujets, bilan, _ = t.analyser(EXEMPLE, REGLES, precedent)
    apres = par_id(sujets)
    assert all(apres[i].numero == n for i, n in avant.items() if i != "710")
    assert apres["709"].numero == avant["710"]
    assert not bilan.sortis


def test_le_meme_tube_contre_un_autre_lot_est_un_autre_sujet(tmp_path):
    precedent = suivi(tmp_path)
    ele = variante(tmp_path, "ele.xml", ("CVC vs STR", "CVC vs ELE"), ("maquettes/STR", "maquettes/ELE"), ("PRJ_STR_R12.rvt", "PRJ_ELE_R03.rvt"),
                   (r"<value>5(\d\d)</value>", r"<value>9\1</value>"), (r"(?s)<trous>.*?</trous>", ""))
    sujets, bilan, _ = t.analyser(ele, REGLES, precedent)
    assert all(s.etat == t.NOUVEAU for s in sujets) and not bilan.sortis and len(bilan.non_controles) == 6


def test_un_appareil_qui_touche_tout_est_signale(tmp_path):
    texte = EXEMPLE.read_text(encoding="utf-8")
    clash = re.search(r'(?s)<clashresult name="Conflit2".*?</clashresult>', texte).group()
    r = tmp_path / "r.xml"
    r.write_text(texte.replace(clash, clash * 60), encoding="utf-8")
    assert any("cause 60 clashs sur 65" in a for a in t.analyser(r, REGLES)[2])
    assert not any("cause" in a for a in t.analyser(EXEMPLE, REGLES)[2])


def test_un_reseau_qui_touche_le_bord_d_un_trou(tmp_path):
    trou = '"trous":[{"forme":"rectangulaire","largeur_mm":600,"hauteur_mm":600,"traversant":true,"contour":[[6.9,5,0.4],[7.5,5,0.4],[7.5,5,1],[6.9,5,1]]}]'
    r = variante(tmp_path, "bord.xml", (r'(\[0,5,3\]\]\]),"trous":\[\]', r"\1," + trou))
    (clash,), = [s.clashs for s in t.analyser(r, REGLES)[0] if s.elements[0][0].id == "705"]
    assert clash.trou == t.TROU_FAUX and "600 x 600" in clash.trou_detail


def test_hors_de_la_zone_n_est_pas_regle(tmp_path):
    precedent = suivi(tmp_path)
    vide = [(r"(?s)<clashresults>.*?</clashresults>", "<clashresults/>")]
    sujets, bilan, _ = t.analyser(variante(tmp_path, "vide.xml", *vide), REGLES, precedent)
    assert (len(sujets), len(bilan.sortis), len(bilan.non_controles)) == (0, 6, 0)
    # Même rapport, limité au-dessus de 52 m : seuls la poutre et la dalle ont été contrôlées.
    haut = variante(tmp_path, "haut.xml", *vide, ('bas="49.5000"', 'bas="52.0000"'))
    _, bilan, _ = t.analyser(haut, REGLES, precedent)
    assert ({a.ligne["ID côté 1"] for a in bilan.sortis}, len(bilan.non_controles)) == ({"702", "704"}, 4)
    # Limité à une zone de coupe autour de la gaine.
    coins = "".join(f'<point x="{x}" y="{y}" z="50"/>' for x, y in ((1009, -475), (1010, -475), (1010, -474), (1009, -474)))
    coupe = variante(tmp_path, "coupe.xml", *vide, ('haut="53.2500" />', f'haut="53.2500">{coins}</zone>'))
    _, bilan, _ = t.analyser(coupe, REGLES, precedent)
    assert ({a.ligne["ID côté 1"] for a in bilan.sortis}, len(bilan.non_controles)) == ({"701"}, 5)


def test_maquette_vide_et_objets_non_controles(tmp_path):
    alertes = t.analyser(EXEMPLE, REGLES)[2]
    assert any("démolis" in a for a in alertes) and not any("Aucun objet" in a or "Navisworks" in a for a in alertes)
    r = variante(tmp_path, "r.xml", ('<right elements="3">', '<right elements="0">'), ("<demolis", '<sans_forme nombre="4">Luminaires</sans_forme><demolis'))
    alertes = t.analyser(r, REGLES)[2]
    assert any("Aucun objet dans la zone contrôlée pour : STR" in a for a in alertes)
    assert any("4 objet(s) sans volume" in a and "Luminaires (4)" in a for a in alertes)


def test_regle_traverse_mal_ecrite(tmp_path):
    chemin = tmp_path / "r.toml"
    chemin.write_text('[[regles]]\nnom = "x"\ntri = "Réservation"\ntraverse = "peut-être"\n', encoding="utf-8")
    with pytest.raises(SystemExit, match="traverse"):
        t.charger_regles(chemin)
