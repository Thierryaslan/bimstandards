"""Le rapport écrit par le plugin Revit « Détecter les clashs », lu par tri-clash.

Les trois exemples viennent du vrai code du plugin, sur de fausses maquettes de synthèse : exemple-clashs-revit.xml avec les lots en lien,
exemple-clashs-copie.xml avec tous les réseaux copiés dans la maquette ouverte, exemple-clashs-partiel.xml avec quelques copies et le reste en lien.
Pour les refaire après un changement (le quatrième fichier n'est que relu) :
    cd .claude/plugin-revit/essais && T=../../skills/tri-clash/tests && dotnet run -- $T/exemple-trous.json $T/exemple-clashs-revit.xml $T/exemple-clashs-copie.xml "" $T/exemple-clashs-partiel.xml
"""
import re
import sys
from pathlib import Path

import pytest
from openpyxl import load_workbook

sys.path.insert(0, str(Path(__file__).parents[1] / "scripts"))
import tri_clash as t  # noqa: E402

EXEMPLE = Path(__file__).parent / "exemple-clashs-revit.xml"
COPIE = Path(__file__).parent / "exemple-clashs-copie.xml"
PARTIEL = Path(__file__).parent / "exemple-clashs-partiel.xml"
REGLES = t.charger_regles(t.REGLES_PAR_DEFAUT)


def variante(dossier, nom, *remplacements, de=EXEMPLE):
    texte = de.read_text(encoding="utf-8")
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


def avec_regles(dossier, *lignes, reglages=""):
    """Les règles par défaut, avec des règles en plus au début."""
    texte = t.REGLES_PAR_DEFAUT.read_text(encoding="utf-8")
    texte = texte.replace("[[regles]]", "\n".join(lignes) + "\n\n[[regles]]", 1)
    if reglages:
        texte = texte.replace("a_part = []", reglages)
    chemin = dossier / "regles.toml"
    chemin.write_text(texte, encoding="utf-8")
    return t.charger_regles(chemin)


def test_regle_limitee_a_un_lot(tmp_path):
    # « lot » : les mots ne visent que l'élément de ce lot. Le voile est STR, le réseau CVC.
    regle = ["[[regles]]", 'nom = "essai"', 'tri = "À ignorer"', 'entre = ["reseau", "paroi"]', 'mots = ["Voile"]']
    ignores = lambda lot: sum(s.raison == "essai" for s in t.analyser(EXEMPLE, avec_regles(tmp_path, *regle, f'lot = "{lot}"'))[0])
    assert ignores("STR") and not ignores("CVC")
    with pytest.raises(SystemExit, match="lot absent"):
        avec_regles(tmp_path, *regle, 'lot = "XYZ"')


def test_meme_categorie():
    def clash(cat_ele, cat_arc):
        e = lambda lot, cat: t.Element(id=lot, nom="appareil", lot=lot, famille="equipement", categorie=t.simplifier(cat))
        return t.Clash("ELE vs ARC", "", "c", "", "new", -10, None, "", "", "", e("ELE", cat_ele), e("ARC", cat_arc))
    regle = {"entre": ["equipement", "equipement"], "lot": "ARC", "meme_categorie": True}
    assert t.correspond(regle, clash("Luminaires", "Luminaires"))
    assert not t.correspond(regle, clash("Luminaires", "Appareils sanitaires"))


def test_reseau_a_plat_ou_qui_monte():
    assert t._horizontal(t.Element(taille=(4, 0.2, 0.2))) and not t._horizontal(t.Element(taille=(0.2, 0.2, 3)))
    assert not t._horizontal(t.Element(taille=(0.3, 0.2, 0.2)))  # un coude


def test_nature_d_apres_le_type(tmp_path):
    texte = t.REGLES_PAR_DEFAUT.read_text(encoding="utf-8")
    chemin = tmp_path / "r.toml"
    chemin.write_text(texte.replace("[types]", '[types]\ncloison = ["Voile"]'), encoding="utf-8")
    raisons = {s.raison for s in t.analyser(EXEMPLE, t.charger_regles(chemin))[0]}
    assert any("cloison" in r for r in raisons)
    chemin.write_text(texte.replace("[types]", '[types]\nmurette = ["Voile"]'), encoding="utf-8")
    with pytest.raises(SystemExit, match="murette"):
        t.charger_regles(chemin)


def test_un_lot_a_part(tmp_path):
    regles = avec_regles(tmp_path, reglages='a_part = ["STR"]')
    sujets, bilan, alertes = t.analyser(EXEMPLE, regles)
    t.ecrire_excel(tmp_path / "s.xlsx", sujets, bilan, alertes, "essai")
    assert {"Sujets", "Sujets STR"} <= set(load_workbook(tmp_path / "s.xlsx").sheetnames)
    # Le suivi retrouve aussi les sujets de l'onglet à part.
    suite, bilan, _ = t.analyser(EXEMPLE, regles, tmp_path / "s.xlsx")
    assert {s.etat for s in suite} == {t.PERSISTANT} and not bilan.sortis
    assert sorted(s.numero for s in suite) == sorted(s.numero for s in sujets)


def test_un_voile_et_son_doublage_restent_avec_la_structure(tmp_path):
    e = lambda i, lot, famille: t.Element(id=i, nom=i, lot=lot, famille=famille)
    c = lambda n, paroi: t.Clash(n, "", n, n, "new", -100, (0, 0, 0), "", "", "", e("tube", "CVC", "canalisation"), paroi, tri=t.RESERVATION)
    voile, doublage, seule = c("1", e("voile", "STR", "paroi")), c("2", e("doublage", "ARC", "cloison")), c("3", e("autre", "ARC", "cloison"))
    seule.point = (9, 9, 9)
    sujets = t.regrouper([voile, doublage, seule], {"a_part": ["ARC"]})
    assert sorted((len(s.clashs), s.a_part) for s in sujets) == [(1, "ARC"), (2, "")]


def test_un_test_ecrit_a_l_envers_est_le_meme():
    assert t.sans_ordre("PLB vs ELE") == t.sans_ordre("ELE vs PLB") != t.sans_ordre("PLB vs STR")


def test_reseau_plus_grand_que_le_trou():
    assert t._plus_grand("Ø218", "trou Ø200 mm") and t._plus_grand("570 x 470", "trou 600 x 400 mm")
    assert not t._plus_grand("Ø100", "trou 3325 x 2950 mm") and not t._plus_grand(None, "trou Ø200 mm")


def test_un_tuyau_couche_dans_la_dalle_n_est_pas_une_reservation(tmp_path):
    # 13,9 m de long dans l'épaisseur : le plugin répond « traverse », mais il n'y a pas de trou à demander.
    r = variante(tmp_path, "r.xml", (r'traverse="oui" forme="\w+" largeur_mm="\d+" hauteur_mm="\d+"',
                                     'traverse="oui" forme="rectangle" largeur_mm="13911" hauteur_mm="125"'))
    s = par_id(t.analyser(r, REGLES)[0])["704"]
    assert s.tri == t.ARBITRER and "couché" in s.raison


# --- Les réseaux de tous les lots copiés dans la même maquette

def resume(sujets):
    return {s.numero: (" / ".join(s.lots), s.tri, s.etat) for s in sujets}


def test_reseaux_copies_le_lot_vient_de_la_fenetre_du_plugin(tmp_path):
    attendu = {"S-001": ("CVC / PLB", t.ARBITRER, t.NOUVEAU), "S-002": ("CVC / ELE", t.ARBITRER, t.NOUVEAU), "S-003": ("CVC / STR", t.RESERVATION, t.NOUVEAU)}
    assert resume(t.analyser(COPIE, REGLES)[0]) == attendu
    # Le nom du fichier ne dit pas le lot de ce qu'il contient, même s'il en cite un.
    r = variante(tmp_path, "r.xml", (r"PRJ_SYN\.rvt", "PRJ_SYN_ELE_CVC.rvt"), de=COPIE)
    assert resume(t.analyser(r, REGLES)[0]) == attendu


def test_niveau_d_une_maquette_sans_files():
    assert {(c.repere, c.niveau) for s in t.analyser(COPIE, REGLES)[0] for c in s.clashs} == {("", "RDC")}


def recopie(dossier, *autres):
    """Le même projet après une nouvelle copie des réseaux : Revit leur donne de nouveaux ID. Le voile en lien garde le sien."""
    return variante(dossier, "recopie.xml", (r"<value>8(\d\d)</value>", r"<value>9\1</value>"), *autres, de=COPIE)


def test_reseaux_recopies_le_suivi_continue(tmp_path):
    precedent = suivi(tmp_path, COPIE)
    classeur = load_workbook(precedent)
    f = classeur["Sujets"]
    f.cell(2, t.COLONNES.index("Commentaire") + 1, "Baisser l'EU de 20 cm")
    classeur.save(precedent)
    sujets, bilan, _ = t.analyser(recopie(tmp_path), REGLES, precedent)
    assert {n: x[2] for n, x in resume(sujets).items()} == dict.fromkeys(("S-001", "S-002", "S-003"), t.PERSISTANT)
    assert sujets[0].suivi["Commentaire"] == "Baisser l'EU de 20 cm" and not bilan.sortis


def test_reseaux_recopies_un_conflit_ailleurs_est_nouveau(tmp_path):
    precedent = suivi(tmp_path, COPIE)
    # Le chemin de câbles a bougé et touche maintenant la gaine 1 m plus loin.
    texte = COPIE.read_text(encoding="utf-8")
    clash = re.search(r'(?s)<clashtest name="CVC vs ELE".*?<pos3f x="([\d.]+)"', texte).group(1)
    r = recopie(tmp_path, (f'<pos3f x="{clash}"', f'<pos3f x="{float(clash) + 1:.4f}"'))
    sujets, bilan, _ = t.analyser(r, REGLES, precedent)
    ele = next(s for s in sujets if "ELE" in s.lots)
    assert (ele.numero, ele.etat) == ("S-004", t.NOUVEAU)
    assert [(a.numero, a.ligne["État"]) for a in bilan.sortis] == [("S-002", t.ABSENT)]


def test_meme_endroit_mais_autres_lots_reste_un_autre_sujet(tmp_path):
    # Réseaux en lien, donc des ID qui durent : le tube PLB corrigé ne prête pas son numéro au câble qui passe au même endroit.
    precedent = suivi(tmp_path, COPIE)
    r = recopie(tmp_path, ("CVC vs PLB", "CVC vs SPK"), ("maquettes/PLB", "maquettes/SPK"))
    sujets, _, _ = t.analyser(r, REGLES, precedent)
    assert next(s for s in sujets if "SPK" in s.lots).etat == t.NOUVEAU


# --- Seuls les réseaux à corriger sont copiés, le reste est en lien

def test_un_reseau_peut_etre_deja_deplace_reste_a_arbitrer_et_se_signale():
    sujets, _, alertes = t.analyser(PARTIEL, REGLES)
    doutes = [s for s in sujets if s.raison.startswith(t.ANCIENNE_PLACE)]
    assert {e.id for s in doutes for c in s.clashs for e in (c.a, c.b)} >= {"2004", "2005"}
    assert all(s.tri == t.ARBITRER and "3014" in s.raison for s in doutes)
    assert any("déjà déplacé" in a and all(s.numero in a for s in doutes) for a in alertes)
    assert any("2 objet(s) des liens" in a and "dont 1 déplacés" in a for a in alertes)


def test_un_doute_ne_ressort_pas_un_clash_ignore(tmp_path):
    r = variante(tmp_path, "r.xml", (r'distance="-0\.\d+"', 'distance="-0.0005"'), de=PARTIEL)
    assert {s.tri for s in t.analyser(r, REGLES)[0]} == {t.IGNORER}


def lien_puis(dossier, *remplacements):
    """Un premier suivi avec tous les lots en lien, puis le même rapport, vidé de ses clashs et modifié."""
    avant = suivi(dossier)
    r = variante(dossier, "vide.xml", (r"(?s)<clashresult .*?</clashresult>", ""), *remplacements)
    bilan = t.analyser(r, REGLES, precedent=avant)[1]
    return len(bilan.sortis), len(bilan.non_controles), bilan


def test_un_rapport_complet_fait_sortir_les_sujets(tmp_path):
    sortis, non_controles, _ = lien_puis(tmp_path)
    assert sortis and not non_controles


@pytest.mark.parametrize("change", [
    (r'<left elements="\d+"', '<left elements="0"'),               # une ligne sans objet à ce niveau
    (r'<left elements="(\d+)"', r'<left elements="\1" ouverte="oui"')])  # les copies du lot, sans son lien
def test_un_rapport_qui_ne_controle_pas_ne_fait_rien_sortir(tmp_path, change):
    sortis, non_controles, bilan = lien_puis(tmp_path, change)
    assert non_controles and not sortis
    # La fois suivante, le suivi s'en souvient encore.
    t.ecrire_excel(tmp_path / "suite.xlsx", [], bilan, [], "essai")
    bilan = t.analyser(tmp_path / "vide.xml", REGLES, precedent=tmp_path / "suite.xlsx")[1]
    assert (len(bilan.sortis), len(bilan.non_controles)) == (0, non_controles)


def test_une_copie_corrigee_sort_meme_sans_son_lien(tmp_path):
    """Tout est copié : un sujet déjà trouvé entre des copies est bien contrôlé par les copies."""
    avant = suivi(tmp_path, COPIE)
    r = variante(tmp_path, "r.xml", (r"(?s)<clashresult .*?</clashresult>", ""), de=COPIE)
    bilan = t.analyser(r, REGLES, precedent=avant)[1]
    assert bilan.sortis and not bilan.non_controles


def test_une_ligne_vide_en_plus_ne_gene_pas(tmp_path):
    """Le même test avec une autre maquette, vide à ce niveau : l'autre ligne a bien contrôlé."""
    vide = ('<clashtest name="CVC vs STR" test_type="hard"><left elements="0" ouverte="oui"><clashselection><locator>maquettes/CVC</locator></clashselection></left>'
            '<right elements="5"><clashselection><locator>maquettes/STR</locator></clashselection></right><clashresults /></clashtest></clashtests>')
    sortis, non_controles, _ = lien_puis(tmp_path, ("</clashtests>", vide))
    assert sortis and not non_controles
