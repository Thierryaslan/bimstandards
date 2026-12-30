import sys
from pathlib import Path

import pytest
from openpyxl import load_workbook

ICI = Path(__file__).resolve().parent
sys.path[:0] = [str(ICI.parent / "scripts"), str(ICI.parent / "exemple")]
import fabriquer_exemple as ex  # noqa: E402
import tri_clash as t  # noqa: E402

PAR_DEFAUT = t.REGLES_PAR_DEFAUT.read_text(encoding="utf-8")


def activer(texte, nom):
    """Enlève les # d'une règle proposée en commentaire."""
    debut = texte.index(f'# [[regles]]\n# nom = "{nom}')
    fin = texte.index("\n\n", debut)
    return texte[:debut] + texte[debut:fin].replace("# ", "") + texte[fin:]


# Règles plus souples que celles par défaut, pour tester aussi ce qui est ignoré.
SOUPLES = activer(PAR_DEFAUT, "Calorifuge").replace("enfoncement_sous_mm = 1\n", "enfoncement_sous_mm = 6\n")
REGLES = t.tomllib.loads(SOUPLES)


def analyser(tmp_path, contenu, precedent=None, nom="r.xml"):
    (tmp_path / nom).write_text(contenu, encoding="utf-8")
    return t.analyser(tmp_path / nom, REGLES, precedent)


def un_test(*clashs, **k):
    return ex.xml_rapport([ex.xml_test("T", list(clashs), **k)])


def trouver(sujets, texte, tri=None):
    r = [s for s in sujets if texte in s.titre and tri in (None, s.tri)]
    assert len(r) == 1, [(s.titre, s.tri) for s in sujets]
    return r[0]


# --- regroupement et tri sur l'exemple complet

def test_gaine_et_coude_sous_12_poutres_font_un_seul_sujet(tmp_path):
    sujets, *_ = analyser(tmp_path, ex.semaine1())
    s = trouver(sujets, "Poutre", t.ARBITRER)
    assert len(s.clashs) == 13 and s.lots == ["CVC", "STR"] and s.niveaux == ["R+2"]
    assert s.penetration_mm == 191


def test_tri_de_l_exemple(tmp_path):
    sujets, _, alertes = analyser(tmp_path, ex.semaine1())
    tri = {s.titre: s.tri for s in sujets}
    assert tri["Tube PVC EU DN100 / Voile béton 20 cm"] == t.RESERVATION
    assert tri["Tube cuivre EF DN32 / Dalle béton 22 cm"] == t.RESERVATION
    assert tri["Tube cuivre EF DN32 / Poutre BA 30x50"] == t.IGNORER  # 3 mm
    assert tri["Laine minérale 25 mm / Cloison 98/48 EI60"] == t.RESERVATION  # exigence feu : pas ignoré
    assert tri["Laine minérale 25 mm (x8) / Cloison 72/48"] == t.IGNORER
    assert alertes == []


def test_aucun_clash_perdu(tmp_path):
    sujets, *_ = analyser(tmp_path, ex.semaine1())
    assert sum(len(s.clashs) for s in sujets) == ex.semaine1().count("<clashresult ")


def test_un_reseau_qui_traverse_trois_murs_donne_trois_reservations(tmp_path):
    murs = [ex.element("STR", "Murs", "Voile", 900 + i) for i in range(3)]
    sujets, *_ = analyser(tmp_path, un_test(*[ex.xml_clash(i, ex.GAINE, m, -0.2, (5 * i, 0, 0)) for i, m in enumerate(murs)]))
    assert [s.tri for s in sujets] == [t.RESERVATION] * 3


def test_tubes_proches_regroupes_et_tubes_eloignes_separes(tmp_path):
    tubes = [ex.element("PLB", "Canalisations", "Tube", 800 + i) for i in range(3)]
    x = [0, 0.3, 4]
    sujets, *_ = analyser(tmp_path, un_test(*[ex.xml_clash(i, a, ex.VOILE, -0.1, (x[i], 0, 0)) for i, a in enumerate(tubes)]))
    assert sorted(len(s.clashs) for s in sujets) == [1, 2]


def test_doublon_et_test_de_jeu_ne_sont_jamais_ignores_comme_contact(tmp_path):
    clash = ex.xml_clash(1, ex.CDC, ex.TUBE_EF, 0)
    assert analyser(tmp_path, un_test(clash, type_test="duplicate"))[0][0].tri == t.ARBITRER
    assert analyser(tmp_path, un_test(ex.xml_clash(1, ex.CDC, ex.TUBE_EF, 0.002), type_test="clearance"))[0][0].tri == t.ARBITRER


def test_element_inconnu_part_en_arbitrage_avec_alerte(tmp_path):
    x = ex.element("ZZZ_9.nwc", "Divers", "Objet bizarre", 5)
    sujets, _, alertes = analyser(tmp_path, un_test(ex.xml_clash(1, x, ex.VOILE, -0.1)))
    assert sujets[0].tri == t.ARBITRER
    assert any("ZZZ_9.nwc" in a for a in alertes) and any("Objet bizarre" in a for a in alertes)


def test_niveau_nomme_toiture_ne_trompe_pas_la_famille(tmp_path):
    sujets, *_ = analyser(tmp_path, un_test(ex.xml_clash(1, ex.CDC, ex.TUBE_EF, -0.1, niveau="Toits")))
    assert {sujets[0].clashs[0].a.famille, sujets[0].clashs[0].b.famille} == {"cable", "canalisation"}


# --- lecture

@pytest.mark.parametrize("unite,distance", [("m", -0.1), ("mm", -100), ("ft", -0.1 / 0.3048), ("cm", -10)])
def test_unites_converties(tmp_path, unite, distance):
    sujets, *_ = analyser(tmp_path, un_test(ex.xml_clash(1, ex.TUBE_EU, ex.VOILE, distance)).replace('units="m"', f'units="{unite}"'))
    assert sujets[0].penetration_mm == 100


def test_groupes_navisworks_lus(tmp_path):
    c = ex.xml_clash(1, ex.TUBE_EU, ex.VOILE, -0.1)
    groupe = f'<clashgroup name="Gaine tech." status="new" distance="-0.1"><clashresults>{c}</clashresults></clashgroup>'
    vide = '<clashgroup name="Vide" status="new" distance="-0.1"></clashgroup>'
    sujets, _, alertes = analyser(tmp_path, un_test(groupe, vide))
    assert len(sujets) == 1 and sujets[0].clashs[0].groupe == "Gaine tech."
    assert any("groupe" in a for a in alertes)


def test_libelles_anglais(tmp_path):
    a, b = ex.element("CVC", "Ducts", "Round Duct", 1), ex.element("STR", "Structural Framing", "UB 305", 2)
    contenu = un_test(ex.xml_clash(1, a, b, -0.1)).replace("ID d'élément", "Element ID").replace("Nom de l'élément", "Item Name")
    c = analyser(tmp_path, contenu)[0][0].clashs[0]
    assert (c.a.id, c.a.famille, c.b.famille, c.a.nom) == ("1", "gaine", "porteur", "Round Duct")


def test_mauvais_fichier_message_clair(tmp_path):
    for contenu in ("pas du xml", "<exchange/>"):
        with pytest.raises(SystemExit, match="XML"):
            analyser(tmp_path, contenu)


@pytest.mark.parametrize("regle", ['tri = "Poubelle"\nentre = ["reseau", "paroi"]', 'tri = "À ignorer"',
                                   'tri = "Réservation"\nentre = ["reseau", "murr"]', 'tri = "Réservation"\npenetration = 3'])
def test_regle_fausse_refusee(tmp_path, regle):
    (tmp_path / "r.toml").write_text(f'[[regles]]\nnom = "x"\n{regle}\n', encoding="utf-8")
    with pytest.raises(SystemExit, match="Règle"):
        t.charger_regles(tmp_path / "r.toml")


# --- d'une semaine à l'autre

def lancer(tmp_path, contenu, dossier, *options):
    if "--regles" not in options:
        (tmp_path / "souples.toml").write_text(SOUPLES, encoding="utf-8")
        options += ("--regles", tmp_path / "souples.toml")
    (tmp_path / f"{dossier}.xml").write_text(contenu, encoding="utf-8")
    t.main([str(tmp_path / f"{dossier}.xml"), "--sortie", str(tmp_path / dossier), *map(str, options)])
    return tmp_path / dossier / "suivi-clash.xlsx"


def lire(excel, onglet="Sujets"):
    rangs = load_workbook(excel)[onglet].iter_rows(values_only=True)
    entete = next(rangs)
    return [dict(zip(entete, r)) for r in rangs]


def test_suivi_sur_trois_semaines(tmp_path):
    s1 = lancer(tmp_path, ex.semaine1(), "s1")
    classeur = load_workbook(s1)
    f = classeur["Sujets"]
    entete = [c.value for c in f[1]]
    rang = next(r for r in range(2, f.max_row + 1) if "Poutre" in f.cell(r, 5).value and f.cell(r, 2).value == t.ARBITRER)
    numero = f.cell(rang, 1).value
    f.cell(rang, entete.index("Commentaire") + 1).value = "Vu en réunion"
    f.cell(rang, entete.index("Tri validé") + 1).value = t.RESERVATION
    classeur.save(s1)

    s2 = lancer(tmp_path, ex.semaine2(), "s2", "--precedent", s1)
    poutres = next(l for l in lire(s2) if l["N°"] == numero)
    # Les fichiers ont changé d'indice (A -> B), le sujet est quand même reconnu.
    assert (poutres["État"], poutres["Clashs"], poutres["Clashs avant"]) == (t.PERSISTANT, 2, 13)
    assert (poutres["Commentaire"], poutres["Tri validé"]) == ("Vu en réunion", t.RESERVATION)
    nouveaux = [set(l["Sujet"].split(" / ")) for l in lire(s2) if l["État"] == t.NOUVEAU]
    assert nouveaux == [{"Chemin de câbles 300 CFO", "Tube PVC EU DN100"}]
    sortis = {l["Sujet"]: l["État"] for l in lire(s2, "Sortis")}
    # Absent du rapport : on ne l'annonce pas résolu. Marqué résolu par Navisworks : oui.
    assert sortis["Tube PVC EU DN100 / Voile béton 20 cm"] == t.ABSENT
    assert t.RESOLU in [e for s, e in sortis.items() if "Chemin de câbles" in s and "EF" in s]
    numero_voile = next(l["N°"] for l in lire(s2, "Sortis") if "EU DN100 / Voile" in l["Sujet"])
    # Le test CVC / ARC n'a pas été relancé : ses sujets ne sont pas déclarés résolus.
    absents = lire(s2, "Non recontrôlés")
    assert absents and not any("Cloison" in s for s in sortis)

    # Semaine 3 : le test revient, les sujets retrouvent leur numéro.
    s3 = lancer(tmp_path, ex.semaine1(), "s3", "--precedent", s2)
    cloisons = {l["N°"] for l in lire(s3) if "Cloison" in l["Sujet"]}
    assert cloisons == {l["N°"] for l in absents}
    revenu = next(l for l in lire(s3) if "EU DN100 / Voile" in l["Sujet"])
    assert (revenu["N°"], revenu["État"]) == (numero_voile, t.REVENU)
    numeros = [l["N°"] for l in lire(s3)]
    assert len(set(numeros)) == len(numeros)


def test_comparaison_avec_ancien_xml(tmp_path):
    (tmp_path / "avant.xml").write_text(ex.semaine1(), encoding="utf-8")
    sujets, bilan, _ = analyser(tmp_path, ex.semaine2(), tmp_path / "avant.xml")
    assert sum(s.etat == t.NOUVEAU for s in sujets) == 1 and bilan.sortis and bilan.non_controles


def test_n_ecrase_pas_le_suivi_precedent(tmp_path):
    s1 = lancer(tmp_path, ex.semaine1(), "s1")
    with pytest.raises(SystemExit, match="écraserait"):
        t.main([str(tmp_path / "s1.xml"), "--precedent", str(s1), "--sortie", str(tmp_path / "s1")])


def test_nom_commencant_par_egal_reste_du_texte(tmp_path):
    x = ex.element("CVC", "Gaines", "=1+1", 5)
    s = lancer(tmp_path, un_test(ex.xml_clash(1, x, ex.VOILE, -0.1)), "s")
    f = load_workbook(s)["Sujets"]
    assert f["E2"].data_type == "s" and f["E2"].value.startswith("=1+1")


def test_rapport_sans_clash(tmp_path):
    assert lire(lancer(tmp_path, un_test(), "vide")) == []


def test_clashs_ignores_sur_une_seule_ligne(tmp_path):
    sujets, *_ = analyser(tmp_path, ex.semaine1())
    assert [len(s.clashs) for s in sujets if "Laine" in s.titre and s.tri == t.IGNORER] == [8]


def valider(excel, tri):
    classeur = load_workbook(excel)
    f = classeur["Sujets"]
    f.cell(2, [c.value for c in f[1]].index("Tri validé") + 1).value = tri
    classeur.save(excel)


@pytest.mark.parametrize("suite,attendu", [
    ([(1, -0.1)], t.IGNORER),            # rien n'a changé : la décision tient
    ([(1, -0.1), (2, -0.1)], None),      # une poutre de plus : à revalider
    ([(1, -0.25)], None),                # enfoncement aggravé : à revalider
])
def test_decision_ignorer_ne_cache_pas_une_aggravation(tmp_path, suite, attendu):
    s1 = lancer(tmp_path, un_test(ex.xml_clash(1, ex.GAINE, ex.poutre(1), -0.1)), "s1")
    valider(s1, t.IGNORER)
    s2 = lancer(tmp_path, un_test(*[ex.xml_clash(i, ex.GAINE, ex.poutre(i), d) for i, d in suite]), "s2", "--precedent", s1)
    assert lire(s2)[0]["Tri validé"] == attendu
    assert lire(s2)[0]["État"] == t.PERSISTANT


def test_contact_devenu_vrai_conflit_est_reclasse(tmp_path):
    s1 = lancer(tmp_path, un_test(ex.xml_clash(1, ex.GAINE, ex.poutre(1), -0.003)), "s1")
    s2 = lancer(tmp_path, un_test(ex.xml_clash(1, ex.GAINE, ex.poutre(1), -0.2)), "s2", "--precedent", s1)
    (ligne,) = lire(s2)
    assert (ligne["Tri proposé"], ligne["État"], ligne["N°"]) == (t.ARBITRER, t.RECLASSE, "S-001")
    assert lire(s2, "Sortis") == []


def test_sans_id_la_comparaison_passe_par_le_guid(tmp_path):
    c = ex.xml_clash(1, ex.TUBE_EU, ex.VOILE, -0.1, guid="g1", avec_id=False)
    s1 = lancer(tmp_path, un_test(c), "s1")
    s2 = lancer(tmp_path, un_test(c), "s2", "--precedent", s1)
    assert lire(s2)[0]["État"] == t.PERSISTANT


def seuil(tmp_path, valeur, avant_traversees):
    """Règles du projet avec un seuil, soit en changeant la première règle, soit au bon endroit."""
    if avant_traversees:
        texte = SOUPLES.replace("enfoncement_sous_mm = 6", f"enfoncement_sous_mm = {valeur}")
    else:
        texte = activer(SOUPLES, "Sous le seuil").replace('(20 mm)"\ntri = "À ignorer"\nenfoncement_sous_mm = 20',
                                                              f'({valeur} mm)"\ntri = "À ignorer"\nenfoncement_sous_mm = {valeur}')
    (tmp_path / "projet.toml").write_text(texte, encoding="utf-8")
    return tmp_path / "projet.toml"


def test_seuil_trop_haut_place_en_tete_est_signale_et_rien_ne_disparait(tmp_path, capsys):
    s1 = lancer(tmp_path, ex.semaine1(), "s1")
    s2 = lancer(tmp_path, ex.semaine2(), "s2", "--precedent", s1, "--regles", seuil(tmp_path, 40, True))
    assert "traversée(s) de mur, dalle ou cloison" in capsys.readouterr().out
    avant = {l["N°"] for l in lire(s1)}
    apres = {l["N°"] for o in ("Sujets", "Sortis", "Non recontrôlés") for l in lire(s2, o)}
    assert avant <= apres
    assert any(str(l["État"]).startswith(t.FUSIONNE) for l in lire(s2, "Sortis"))


def test_seuil_au_bon_endroit_garde_les_reservations(tmp_path):
    s = lancer(tmp_path, ex.semaine1(), "s", "--regles", seuil(tmp_path, 40, False))
    tri = {l["Sujet"]: l["Tri proposé"] for l in lire(s)}
    assert tri["Tube cuivre EF DN32 / Dalle béton 22 cm"] == t.RESERVATION
    assert [v for k, v in tri.items() if "Chemin de câbles" in k and "EF" in k] == [t.IGNORER]


def test_historique_garde_les_sortis_des_semaines_passees(tmp_path):
    a, b = ex.xml_clash(1, ex.TUBE_EU, ex.VOILE, -0.1), ex.xml_clash(2, ex.CDC, ex.TUBE_EF, -0.1)
    precedent = lancer(tmp_path, un_test(a, b), "s1")
    for n, contenu in enumerate([un_test(b), un_test(b), un_test(a, b)], 2):
        precedent = lancer(tmp_path, contenu, f"s{n}", "--precedent", precedent)
        if n < 4:
            assert len(lire(precedent, "Sortis")) == 1
    assert sorted((l["N°"], l["État"]) for l in lire(precedent)) == [("S-001", t.PERSISTANT), ("S-002", t.REVENU)]
    assert lire(precedent, "Sortis") == []


def test_exemple_a_jour():
    """Les XML livrés correspondent au générateur."""
    for nom, contenu in (("semaine-1", ex.semaine1()), ("semaine-2", ex.semaine2())):
        assert (ICI.parent / "exemple" / f"{nom}.xml").read_text(encoding="utf-8") == contenu


# --- export minimal : sans chemin d'élément, lots donnés seulement par les jeux de sélection du test

def objet(ident, nom, calque):
    return (f"<clashobject><objectattribute><name>ID d'élément</name><value>{ident}</value></objectattribute>"
            f"<layer>{calque}</layer><smarttags><smarttag><name>Elément Nom</name><value>{nom}</value></smarttag>"
            "<smarttag><name>Elément Type</name><value>Solide</value></smarttag></smarttags></clashobject>")


def ligne(balise, n, a, b, d=-0.05):
    return (f'<{balise} name="{n}" guid="g-{n}" status="new" distance="{d}"><clashpoint><pos3f x="{n}0" y="1" z="2"/>'
            f"</clashpoint><gridlocation>A-F 02 : RDC</gridlocation><clashobjects>{a}{b}</clashobjects></{balise}>")


GAUCHE, DROITE = "lcop_selection_set_tree/X/MAQ CVC", "lcop_selection_set_tree/X/MAQ FLS;lcop_selection_set_tree/X/MAQ PLB;lcop_selection_set_tree/X/MAQ ELE"


def rapport_minimal(droite=DROITE):
    lignes = [ligne("clashgroup", 1, objet(11, "Acier inoxydable", "RDC"), objet(21, "Chemin de câbles avec raccords", "N0")),
              ligne("clashgroup", 2, objet(12, "AR", "RDC"), objet(22, "PRJ_CFO_DALLE", "N0")),
              ligne("clashresult", 3, objet(12, "AR", "RDC"), objet(23, "PVC", "BIM_N0")),
              ligne("clashresult", 4, objet(13, "AS", "RDC"), objet(24, "Isolation - Laine", "BIM_N0"))]
    return ex.xml_rapport([ex.xml_test("CVC vs PLB ELE", lignes, gauche=GAUCHE, droite=droite)])


def test_lots_deduits_des_jeux_de_selection(tmp_path):
    sujets, _, alertes = analyser(tmp_path, rapport_minimal())
    clashs = sorted((c for s in sujets for c in s.clashs), key=lambda c: c.guid)
    assert [c.a.lot for c in clashs] == ["CVC"] * 4
    assert [c.b.lot for c in clashs] == ["ELE", "ELE", "FLS ou PLB ou ELE", "FLS ou PLB ou ELE"]
    assert [c.b.famille for c in clashs] == ["cable", "reseau", "reseau", "calorifuge"]
    assert {c.raison for c in clashs} == {"Deux réseaux au même endroit"}
    assert {c.niveau for c in clashs} == {"RDC"} and clashs[0].repere == "A-F 02"
    texte = " ".join(alertes)
    assert "2 groupe(s)" in texte and "Chemin des éléments absent" in texte and "2 élément(s) de lot incertain" in texte and "PVC (ID 23)" in texte
    assert "nature non reconnue" not in texte


def test_noms_de_niveaux_relies(tmp_path):
    sans_grille = rapport_minimal().replace("<gridlocation>A-F 02 : RDC</gridlocation>", "").replace("<layer>RDC<", "<layer>N0<")
    (tmp_path / "r.xml").write_text(sans_grille, encoding="utf-8")
    regles = t.tomllib.loads(PAR_DEFAUT.replace('# "N01" = "R+1"', '"N0" = "RDC"'))
    sujets, *_ = t.analyser(tmp_path / "r.xml", regles)
    assert {n for s in sujets for n in s.niveaux} == {"RDC"}


def test_preciser_un_lot_ne_perd_pas_le_suivi(tmp_path):
    s1 = lancer(tmp_path, rapport_minimal(), "s1")
    s2 = lancer(tmp_path, rapport_minimal(DROITE.split(";")[1]), "s2", "--precedent", s1)
    assert {l["État"] for l in lire(s2)} == {t.PERSISTANT}
    assert {l["Lot 2"] for l in lire(s2, "Détail")} == {"PLB"}


@pytest.mark.parametrize("mm,tri", [(0.9, t.IGNORER), (1, t.ARBITRER), (4, t.ARBITRER)])
def test_par_defaut_seul_un_contact_de_moins_de_1_mm_est_ignore(tmp_path, mm, tri):
    (tmp_path / "r.xml").write_text(un_test(ex.xml_clash(1, ex.CDC, ex.TUBE_EF, -mm / 1000)), encoding="utf-8")
    assert t.analyser(tmp_path / "r.xml", t.charger_regles(t.REGLES_PAR_DEFAUT))[0][0].tri == tri


def test_par_defaut_l_exemple_n_ignore_que_l_approuve(tmp_path):
    (tmp_path / "r.xml").write_text(ex.semaine1(), encoding="utf-8")
    sujets, *_ = t.analyser(tmp_path / "r.xml", t.charger_regles(t.REGLES_PAR_DEFAUT))
    assert [s.raison for s in sujets if s.tri == t.IGNORER] == ["Déjà approuvé dans Navisworks"]


def test_jeu_de_selection_inconnu_ne_donne_pas_de_lot(tmp_path):
    sujets, _, alertes = analyser(tmp_path, rapport_minimal(DROITE + ";lcop_selection_set_tree/X/MAQ ZZZ"))
    assert {c.b.lot for s in sujets for c in s.clashs} == {t.LOT_INCONNU}
    assert any("maquette non indiquée" in a for a in alertes)


def test_lot_non_declare_refuse(tmp_path):
    (tmp_path / "r.toml").write_text('[lots]\nCVC = ["CVC"]\n[familles]\ncable = ["PLOMB"]\n', encoding="utf-8")
    with pytest.raises(SystemExit, match="PLOMB"):
        t.charger_regles(tmp_path / "r.toml")


# --- export complet : maquettes Revit liées, chemin catégorie / famille / type / matériau

def objet_revit(ident, maquette, niveau, *chemin):
    noeuds = ["Fichier", "PRJ_SYNTHESE.nwd", f"{maquette}.rvt : 53 : emplacement &lt;Non partagé&gt;", niveau, *chemin]
    return objet(ident, chemin[-1], niveau).replace("</layer>", "</layer><pathlink>" + "".join(
        f"<node>{n}</node>" for n in noeuds) + "</pathlink>")


def clash_revit(n, x, a, b, d=-0.05):
    return ligne("clashresult", n, a, b, d).replace(f'x="{n}0"', f'x="{x}"')


def gaine(i):
    return objet_revit(i, "PRJ_7010_RDC", "RDC", "Gaine", "Gaine rectangulaire", "Piquage et coude", "Gaine rectangulaire", "AR")


def chemin_cables(i):
    return objet_revit(i, "PRJ_7020_A", "N0", "Chemins de câbles", "Chemin de câbles avec raccords", "Par défaut",
                       "Chemin de câbles avec raccords", "Solide")


CODES = PAR_DEFAUT.replace('CVC = [', 'CVC = ["7010", ').replace('ELE = [', 'ELE = ["7020", ')


def analyser_revit(tmp_path, *clashs, regles=CODES):
    (tmp_path / "r.xml").write_text(ex.xml_rapport([ex.xml_test("T", list(clashs), gauche=GAUCHE, droite=DROITE)]), encoding="utf-8")
    return t.analyser(tmp_path / "r.xml", t.tomllib.loads(regles))


def test_maquette_liee_donne_le_lot_et_le_vrai_nom(tmp_path):
    tube = objet_revit(3, "PRJ_7020_A", "N0", "Accessoire de canalisation", "Vanne", "DN20", "Vanne", "Poignée Rouge")
    iso = objet_revit(4, "PRJ_7010_RDC", "RDC", "Isolations des canalisations", "Isolation des canalisations", "Calorifuge",
                      "Isolation des canalisations", "Acier inoxydable")
    sujets, _, alertes = analyser_revit(tmp_path, clash_revit(1, 0, gaine(1), chemin_cables(2)), clash_revit(2, 50, iso, tube))
    elements = {e.id: (e.lot, e.famille, e.nom, e.fichier) for s in sujets for c in s.clashs for e in (c.a, c.b)}
    assert elements == {
        "1": ("CVC", "gaine", "Gaine rectangulaire (AR)", "PRJ_7010_RDC.rvt"),
        "2": ("ELE", "cable", "Chemin de câbles avec raccords", "PRJ_7020_A.rvt"),
        "3": ("ELE", "canalisation", "Vanne", "PRJ_7020_A.rvt"),
        "4": ("CVC", "calorifuge", "Isolation des canalisations Calorifuge", "PRJ_7010_RDC.rvt")}
    assert alertes == []


def test_maquette_sans_lot_connu_est_nommee(tmp_path):
    vanne = objet_revit(3, "PRJ_7030_X", "N0", "Canalisation", "Canalisation", "Inox", "Canalisation", "Acier")
    _, _, alertes = analyser_revit(tmp_path, clash_revit(1, 0, gaine(1), vanne))
    assert [a for a in alertes if "PRJ_7030_X.rvt" in a and "FLS ou PLB ou ELE" in a]


def test_mur_porte_le_nom_de_son_type(tmp_path):
    mur = objet_revit(9, "PRJ_STR_A", "N0", "Murs", "Mur de base", "Voile béton 20", "Mur de base", "Béton")
    sujets, *_ = analyser_revit(tmp_path, clash_revit(1, 0, gaine(1), mur))
    assert (sujets[0].titre, sujets[0].lots, sujets[0].tri) == ("Gaine rectangulaire (AR) / Voile béton 20", ["CVC", "STR"], t.RESERVATION)


def test_entre_reseaux_un_sujet_par_endroit(tmp_path):
    cdc = chemin_cables(2)
    sujets, *_ = analyser_revit(tmp_path, clash_revit(1, 0, gaine(1), cdc), clash_revit(2, 4, gaine(3), cdc),
                                clash_revit(3, 15, gaine(4), cdc))
    assert sorted(len(s.clashs) for s in sujets) == [1, 2]
    # Le côté 1 reste le même lot dans tout le sujet, pour coller les ID dans la bonne maquette.
    for s in sujets:
        assert [{e.lot for e in cote} for cote in s.elements] == [{"CVC"}, {"ELE"}]


def test_sujets_classes_par_enfoncement(tmp_path):
    sujets, *_ = analyser_revit(tmp_path, clash_revit(1, 0, gaine(1), chemin_cables(2), -0.01), clash_revit(2, 50, gaine(3), chemin_cables(4), -0.09))
    assert [s.penetration_mm for s in sujets] == [90, 10]


def test_decouper_un_test_garde_le_suivi(tmp_path):
    def rapport(nom, *tests):
        (tmp_path / nom).write_text(ex.xml_rapport([ex.xml_test(n, l, gauche=GAUCHE, droite=DROITE) for n, l in tests]), encoding="utf-8")
        return tmp_path / nom
    regles = t.tomllib.loads(CODES)
    a, b = clash_revit(1, 0, gaine(1), chemin_cables(2)), clash_revit(2, 50, gaine(3), chemin_cables(4))
    avant = rapport("avant.xml", ("CVC vs PLB ELE", [a, b]))
    # Navisworks donne de nouveaux GUID aux clashs d'un nouveau test.
    a2, b2 = (x.replace('guid="', 'guid="n') for x in (a, b))
    sujets, bilan, _ = t.analyser(rapport("apres.xml", ("CVC vs ELE", [a2, b2])), regles, avant)
    assert [(s.numero, s.etat) for s in sujets] == [("S-001", t.PERSISTANT), ("S-002", t.PERSISTANT)]
    assert not bilan.sortis and not bilan.non_controles
    # L'ancien test est toujours là : un clash du nouveau test est bien un autre clash.
    sujets, *_ = t.analyser(rapport("deux.xml", ("CVC vs PLB ELE", []), ("CVC vs ELE", [a2])), regles, avant)
    assert [s.etat for s in sujets] == [t.NOUVEAU]


def test_architecture_nommee_et_classee(tmp_path):
    def arc(i, *chemin):
        return objet_revit(i, "PRJ_9999_X", "RDC", *chemin)
    paires = [("Portes", "Porte simple", "90 x 204", "Porte simple", "Bois"), ("Plafonds", "Plafond composé", "Dalles 600", "Plafond composé", "Fibre"),
              ("Murs", "Mur de base", "Cloison 98", "Mur de base", "Plâtre"), ("Modèles génériques", "Trémie", "200", "Trémie", "Solide")]
    clashs = [clash_revit(n + 1, n * 30, gaine(n + 1), arc(90 + n, *p)) for n, p in enumerate(paires)]
    (tmp_path / "r.xml").write_text(ex.xml_rapport([ex.xml_test("CVC vs ARC", clashs, gauche=GAUCHE, droite="lcop_selection_set_tree/A/ARC")]), encoding="utf-8")
    sujets, _, alertes = t.analyser(tmp_path / "r.xml", t.tomllib.loads(CODES))
    assert {(s.tri, s.titre.split(" / ")[1], " / ".join(s.lots)) for s in sujets} == {
        (t.ARBITRER, "Porte simple", "CVC / ARC"), (t.ARBITRER, "Dalles 600", "CVC / ARC"),
        (t.RESERVATION, "Cloison 98", "CVC / ARC"), (t.ARBITRER, "Trémie", "CVC / ARC")}
    assert len(alertes) == 1 and "Trémie" in alertes[0]


def test_nom_du_sujet_independant_de_l_ordre_du_rapport(tmp_path):
    coude = objet_revit(5, "PRJ_7010_RDC", "RDC", "Raccords de gaine", "Coude", "3D", "Coude", "AR")
    l = [clash_revit(1, 0, gaine(1), chemin_cables(2), -0.01), clash_revit(2, 0.2, coude, chemin_cables(2), -0.04)]
    titres = {analyser_revit(tmp_path, *ordre)[0][0].titre for ordre in (l, l[::-1])}
    assert titres == {"Coude (AR) + 1 autre / Chemin de câbles avec raccords"}


# --- réseaux contre structure et architecture

def mur(i, nom="Voile 20"):
    return objet_revit(i, "PRJ_STR_A", "N0", "Murs", "Mur de base", nom, "Mur de base", "Béton")


def isolant(i, quoi="gaines"):
    return objet_revit(i, "PRJ_7010_RDC", "RDC", f"Isolations des {quoi}", f"Isolation des {quoi}", "Calo", f"Isolation des {quoi}", "Laine")


def prise(i=5):
    return objet_revit(i, "PRJ_7020_A", "N0", "Installations électriques", "Prise", "2P+T", "Prise", "Blanc")


def test_volume_de_piece_ignore_mais_visible(tmp_path):
    piece = objet_revit(8, "PRJ_ARC_A", "RDC", "Pièces", "Salle 12", "Solide")
    sujets, _, alertes = analyser_revit(tmp_path, clash_revit(1, 0, gaine(1), piece, -0.6), clash_revit(2, 90, gaine(2), mur(9), -0.3))
    assert {(s.tri, s.raison) for s in sujets} == {(t.IGNORER, "Volume de pièce Revit, pas un objet"),
                                                  (t.RESERVATION, "Réseau qui traverse un mur, un sol ou un toit")}
    assert alertes == []


@pytest.mark.parametrize("objet_, mm, tri", [
    (gaine(1), 39, t.ARBITRER), (gaine(1), 41, t.RESERVATION), (prise(), 60, t.ARBITRER), (isolant(1), 12, t.ARBITRER)])
def test_simple_contact_avec_un_mur_n_est_pas_une_reservation(tmp_path, objet_, mm, tri):
    sujets, *_ = analyser_revit(tmp_path, clash_revit(1, 0, objet_, mur(9), -mm / 1000))
    assert [s.tri for s in sujets] == [tri]


@pytest.mark.parametrize("d_gaine, tri", [(-0.02, t.ARBITRER), (-0.2, t.RESERVATION)])
def test_l_isolant_suit_sa_gaine(tmp_path, d_gaine, tri):
    clashs = [clash_revit(1, 0, isolant(2), mur(9), d_gaine - 0.025), clash_revit(2, 0.8, gaine(1), mur(9), d_gaine)]
    sujets, *_ = analyser_revit(tmp_path, *clashs)
    assert [(s.tri, len(s.clashs)) for s in sujets] == [(tri, 2)]
    # Un tuyau tout proche n'est pas la gaine de cet isolant.
    tube = objet_revit(3, "PRJ_7010_RDC", "RDC", "Canalisation", "Canalisation", "Acier", "Canalisation", "Acier")
    sujets, *_ = analyser_revit(tmp_path, clash_revit(1, 0, isolant(2), mur(9), -0.013), clash_revit(2, 0.7, tube, mur(9), -0.06))
    assert sorted(s.tri for s in sujets) == sorted([t.ARBITRER, t.RESERVATION])


def test_un_trou_dans_un_voile_et_son_doublage_fait_une_reservation(tmp_path):
    doublage = objet_revit(7, "PRJ_ARC_A", "RDC", "Murs", "Mur de base", "Doublage", "Mur de base", "Plâtre")
    sujets, *_ = analyser_revit(tmp_path, clash_revit(1, 0, gaine(1), mur(9), -0.2), clash_revit(2, 0.2, gaine(1), doublage, -0.2))
    assert [(s.tri, sorted(s.lots)) for s in sujets] == [(t.RESERVATION, ["ARC", "CVC", "STR"])]


def test_appareils_de_meme_id_suivis_par_leur_position(tmp_path):
    def rapport(nom, *x):
        # Nouveaux GUID à chaque rapport : seule la position distingue les exemplaires.
        clashs = [clash_revit(i, v, prise(), mur(9), -0.01).replace('guid="', f'guid="{nom}') for i, v in enumerate(x)]
        (tmp_path / nom).write_text(ex.xml_rapport([ex.xml_test("T", clashs, gauche=GAUCHE, droite=DROITE)]), encoding="utf-8")
        return tmp_path / nom
    regles = t.tomllib.loads(CODES)
    lancer(tmp_path, rapport("a.xml", 0, 20, 40).read_text(encoding="utf-8"), "a")
    excel = tmp_path / "a" / "suivi-clash.xlsx"
    numeros = {l["N°"]: l["X (m)"] for l in lire(excel, "Détail")}
    assert sorted(numeros.values()) == [0, 20, 40]
    sujets, bilan, alertes = t.analyser(rapport("b.xml", 40, 0, 60), regles, excel)
    assert {(s.clashs[0].point[0], s.etat) for s in sujets} == {(0, t.PERSISTANT), (40, t.PERSISTANT), (60, t.NOUVEAU)}
    assert all(numeros.get(s.numero) == s.clashs[0].point[0] for s in sujets if s.etat == t.PERSISTANT)
    assert [numeros[a.numero] for a in bilan.sortis] == [20]
    assert [a for a in alertes if "même ID" in a and "Prise" in a]


def test_jeu_sans_aucun_clash_signale(tmp_path):
    tests = [ex.xml_test("A", [clash_revit(1, 0, gaine(1), mur(9), -0.2)], gauche="x/MAQ CVC", droite="x/MAQ STR"),
             ex.xml_test("B", [], gauche="x/MAQ CVC", droite="x/MAQ ARC")]
    (tmp_path / "r.xml").write_text(ex.xml_rapport(tests), encoding="utf-8")
    alertes = t.analyser(tmp_path / "r.xml", t.tomllib.loads(CODES))[2]
    assert len(alertes) == 1 and "MAQ ARC" in alertes[0] and "MAQ CVC" not in alertes[0]
