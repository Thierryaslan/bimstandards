# -*- coding: utf-8 -*-
"""Liste les trous des murs, dalles, radiers et toits de la maquette ouverte. Lecture seule.

Sans sélection : écrit trous-<maquette>.json (à donner à tri-clash) et le même contenu en .csv (à ouvrir dans Excel).
Avec un mur ou une dalle sélectionné : affiche seulement ses trous, sans écrire de fichier.

Les trous sont lus dans la forme réelle de la paroi : peu importe qu'ils viennent d'une réservation, d'une ouverture
ou d'un profil modifié, et peu importe ce qui est masqué dans la vue.

Revit 2023 à 2025. Écrit pour les deux moteurs de pyRevit, IronPython 2.7 et 3.4 : pas de f-string.
"""
from __future__ import division, print_function, unicode_literals

import datetime
import io
import json
import math
import re

VERSION_FORMAT = 1
PIED = 0.3048  # Revit compte en pieds, quelle que soit l'unité affichée
CATEGORIES = ("OST_Walls", "OST_Floors", "OST_StructuralFoundation", "OST_Roofs")
MEME_DIRECTION = 0.95  # cosinus : accepte une dalle avec une pente


# ------------------------------------------------------------------ géométrie (sans Revit, en mètres)

def moins(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def scalaire(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def vectoriel(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def norme(a):
    return math.sqrt(scalaire(a, a))


def unitaire(a):
    n = norme(a)
    return (a[0] / n, a[1] / n, a[2] / n)


def centre(points):
    """Milieu de la boîte qui entoure les points."""
    return tuple((min(p[i] for p in points) + max(p[i] for p in points)) / 2 for i in range(3))


def aire(contour):
    total = (0.0, 0.0, 0.0)
    for i, p in enumerate(contour):
        v = vectoriel(moins(p, contour[0]), moins(contour[(i + 1) % len(contour)], contour[0]))
        total = (total[0] + v[0], total[1] + v[1], total[2] + v[2])
    return norme(total) / 2


def etendue(points, axe):
    valeurs = [scalaire(p, axe) for p in points]
    return max(valeurs) - min(valeurs)


def mesurer(contour, normale):
    """(forme, largeur, hauteur). Dans un mur, la hauteur est verticale ; dans une dalle, la largeur est le grand côté."""
    c = centre(contour)
    rayons = [norme(moins(p, c)) for p in contour]
    if len(contour) >= 6 and max(rayons) - min(rayons) <= 0.02 * max(rayons) + 0.001:
        return "rond", 2 * max(rayons), 2 * max(rayons)
    if abs(normale[2]) < 0.7:
        u = unitaire(vectoriel((0.0, 0.0, 1.0), normale))
        largeur, hauteur = etendue(contour, u), etendue(contour, vectoriel(normale, u))
    else:
        cotes = [moins(contour[(i + 1) % len(contour)], p) for i, p in enumerate(contour)]
        u = unitaire(max(cotes, key=norme))
        cotes = etendue(contour, u), etendue(contour, vectoriel(normale, u))
        largeur, hauteur = max(cotes), min(cotes)
    plein = aire(contour) >= 0.98 * largeur * hauteur
    return "rectangulaire" if plein else "autre", largeur, hauteur


def decrire_paroi(faces):
    """Bords et trous d'une paroi, d'après ses faces planes : [(normale, aire, [contour, ...]), ...].

    Un trou est un contour intérieur d'une des deux grandes faces. S'il est sur les deux, il traverse.
    """
    groupes = []  # [direction, aire totale, faces]
    for face in faces:
        for g in groupes:
            if abs(scalaire(g[0], face[0])) > MEME_DIRECTION:
                g[1] += face[1]
                g[2].append(face)
                break
        else:
            groupes.append([face[0], face[1], [face]])
    direction, _, grandes = max(groupes, key=lambda g: g[1])

    cotes = {True: ([], []), False: ([], [])}  # côté -> (bords, trous)
    for normale, _, contours in grandes:
        contours = sorted((c for c in contours if len(c) > 2), key=aire, reverse=True)
        if contours:
            bords, trous = cotes[scalaire(normale, direction) > 0]
            bords.append(contours[0])
            trous.extend(c for c in contours[1:] if aire(c) > 1e-5)

    def ecart(a, b):
        """Distance entre deux trous, vus dans l'axe de la paroi."""
        d = moins(centre(a), centre(b))
        n = scalaire(d, direction)
        return norme(moins(d, (direction[0] * n, direction[1] * n, direction[2] * n)))

    trouves, dos = [], list(cotes[False][1])
    for contour in cotes[True][1]:
        _, l, h = mesurer(contour, direction)
        proche = min(dos, key=lambda autre: ecart(contour, autre)) if dos else None
        traverse = proche is not None and ecart(contour, proche) <= max(0.05, min(l, h) / 4)
        if traverse:
            dos.remove(proche)
            contour = min(contour, proche, key=aire)  # la section qui passe vraiment
        trouves.append((contour, traverse))
    trouves.extend((contour, False) for contour in dos)

    trous = []
    for contour, traverse in trouves:
        forme, l, h = mesurer(contour, direction)
        trous.append({"forme": forme, "largeur_mm": int(round(l * 1000)), "hauteur_mm": int(round(h * 1000)),
                      "traversant": traverse, "contour": contour})
    trous.sort(key=lambda t: centre(t["contour"]))
    return {"bords": cotes[True][0] or cotes[False][0], "trous": trous}


def changer_repere(point, repere):
    """repere : origine, axe X et axe Y de la maquette, exprimés dans le repère voulu."""
    o, x, y = repere
    return (o[0] + point[0] * x[0] + point[1] * y[0], o[1] + point[0] * x[1] + point[1] * y[1], o[2] + point[2])


def dimensions(trou):
    if trou["forme"] == "rond":
        return "Ø{0}".format(trou["largeur_mm"])
    return "{0} x {1}".format(trou["largeur_mm"], trou["hauteur_mm"])


# ------------------------------------------------------------------ lecture de la maquette

def numero(identifiant):
    """ElementId.Value depuis Revit 2024, IntegerValue avant."""
    return int(identifiant.Value if hasattr(identifiant, "Value") else identifiant.IntegerValue)


def en_metres(xyz):
    return (xyz.X * PIED, xyz.Y * PIED, xyz.Z * PIED)


def lire_reperes(DB, doc):
    """Navisworks peut utiliser les coordonnées partagées ou celles du projet : tri-clash trouvera lesquelles."""
    def partage(x, y):
        p = doc.ActiveProjectLocation.GetProjectPosition(DB.XYZ(x, y, 0.0))
        return (p.EastWest * PIED, p.NorthSouth * PIED, p.Elevation * PIED)
    portee = 100.0
    o, x, y = partage(0.0, 0.0), partage(portee, 0.0), partage(0.0, portee)
    axe = lambda p: tuple(v / (portee * PIED) for v in moins(p, o))
    base = en_metres(DB.BasePoint.GetProjectBasePoint(doc).Position)
    droits = [(1.0, 0.0, 0.0), (0.0, 1.0, 0.0)]
    return {"partage": [o, axe(x), axe(y)], "interne": [(0.0, 0.0, 0.0)] + droits,
            "point de base": [(-base[0], -base[1], -base[2])] + droits}


def lire_faces(DB, element, options):
    """(faces planes, plus grande aire plane, plus grande aire courbe)."""
    faces, courbes = [], [0.0]

    def contour(boucle):
        points = []
        for courbe in boucle:
            points.extend(en_metres(p) for p in list(courbe.Tessellate())[:-1])  # le dernier est le premier de la suivante
        return points

    def parcourir(geometrie):
        for objet in geometrie:
            if isinstance(objet, DB.GeometryInstance):
                parcourir(objet.GetInstanceGeometry())
            elif isinstance(objet, DB.Solid) and objet.Volume > 0:
                for face in objet.Faces:
                    if isinstance(face, DB.PlanarFace):
                        n = face.FaceNormal
                        faces.append(((n.X, n.Y, n.Z), face.Area * PIED ** 2,
                                      [contour(b) for b in face.GetEdgesAsCurveLoops()]))
                    else:
                        courbes.append(face.Area * PIED ** 2)

    geometrie = element.get_Geometry(options)
    if geometrie is not None:
        parcourir(geometrie)
    return faces, max([f[1] for f in faces] or [0.0]), max(courbes)


def lire_paroi(DB, doc, element, options):
    """Description d'une paroi, ou None si elle n'a pas de volume (mur-rideau, mur empilé)."""
    niveau = doc.GetElement(element.LevelId)
    fiche = {"categorie": element.Category.Name, "type": element.Name, "niveau": niveau.Name if niveau else "",
             "altitude_niveau": niveau.ProjectElevation * PIED if niveau else None}
    try:
        faces, plane, courbe = lire_faces(DB, element, options)
        if not plane and not courbe:
            return None
        if courbe > plane:
            fiche["non_lu"] = "paroi courbe"
        else:
            fiche.update(decrire_paroi(faces))
    except Exception as e:  # une paroi illisible ne doit pas arrêter les autres, mais elle est signalée
        fiche["non_lu"] = "forme illisible ({0})".format(e)
    return fiche


def chercher_parois(DB, doc, ids=None):
    parois = []
    for nom in CATEGORIES:
        filtre = DB.FilteredElementCollector(doc, ids) if ids is not None else DB.FilteredElementCollector(doc)
        parois.extend(filtre.OfCategory(getattr(DB.BuiltInCategory, nom)).WhereElementIsNotElementType())
    return parois


# ------------------------------------------------------------------ sorties

COLONNES = ["ID paroi", "Catégorie", "Type", "Niveau", "Forme", "Largeur (mm)", "Hauteur (mm)", "Traversant",
            "Bas du trou / niveau (m)", "X centre (m)", "Y centre (m)", "Z centre (m)"]


def ligne_trou(identifiant, fiche, trou, repere):
    """X, Y et Z sont en coordonnées partagées."""
    bas = min(p[2] for p in trou["contour"])
    hauteur = "" if fiche["altitude_niveau"] is None else "{0:.2f}".format(bas - fiche["altitude_niveau"])
    return ([identifiant, fiche["categorie"], fiche["type"], fiche["niveau"], trou["forme"], trou["largeur_mm"],
             trou["hauteur_mm"], "oui" if trou["traversant"] else "vu d'un seul côté", hauteur]
            + ["{0:.3f}".format(v) for v in changer_repere(centre(trou["contour"]), repere)])


def ecrire(chemin, maquette, version, reperes, parois):
    def arrondir(contour):
        return [[round(v, 4) for v in p] for p in contour]
    fiches = {}
    for identifiant, fiche in parois:
        fiche = dict(fiche)
        if "trous" in fiche:
            fiche["bords"] = [arrondir(c) for c in fiche["bords"]]
            fiche["trous"] = [dict(t, contour=arrondir(t["contour"])) for t in fiche["trous"]]
        fiches[str(identifiant)] = fiche
    contenu = {"format": "trous-revit", "version": VERSION_FORMAT, "maquette": maquette, "revit": version,
               "date": datetime.date.today().isoformat(), "reperes": reperes, "parois": fiches}
    with io.open(chemin, "w", encoding="utf-8") as f:
        # Sans ensure_ascii=False, IronPython 2.7 échoue sur le premier accent.
        f.write(json.dumps(contenu, ensure_ascii=False))

    lignes = [COLONNES] + [ligne_trou(i, fiche, t, reperes["partage"]) for i, fiche in parois
                           for t in fiche.get("trous", [])]
    tableau = re.sub(r"\.json$", "", chemin) + ".csv"
    texte = "\ufeff"  # pour qu'Excel lise les accents ; avec l'encodage utf-8-sig, IronPython le répète à chaque ligne
    for rang, ligne in enumerate(lignes):
        cases = ["{0}".format(v).replace(";", ",") for v in ligne]
        if rang:  # virgule décimale, pour un Excel français
            cases[8:] = [v.replace(".", ",") for v in cases[8:]]
        texte += ";".join(cases) + "\n"
    with io.open(tableau, "w", encoding="utf-8") as f:
        f.write(texte)
    return tableau


def montrer_selection(sortie, selection, reperes):
    for element, fiche in selection:
        sortie.print_md("### {0} {1}".format(fiche["type"], sortie.linkify(element.Id)))
        if "non_lu" in fiche:
            print("Non contrôlé : {0}.".format(fiche["non_lu"]))
        elif not fiche["trous"]:
            print("Aucun trou à l'intérieur de cette paroi.")
        else:
            lignes = []
            for t in fiche["trous"]:
                l = ligne_trou("", fiche, t, reperes["partage"])
                lignes.append([t["forme"], dimensions(t)] + l[7:])
            sortie.print_table(lignes, columns=["Forme", "Dimensions (mm)"] + COLONNES[7:])
    print("Les ouvertures qui touchent le bord de la paroi (porte, passage en tête de voile) ne sont pas dans cette liste.")
    print("Pour créer le fichier de toute la maquette : ne sélectionne rien, puis relance.")


def main():
    from pyrevit import DB, forms, revit, script
    doc = revit.doc
    if doc is None or doc.IsFamilyDocument:
        forms.alert("Ouvre d'abord la maquette structure.")
        return
    options = DB.Options()
    options.DetailLevel = DB.ViewDetailLevel.Fine
    sortie = script.get_output()
    reperes = lire_reperes(DB, doc)

    ids = revit.uidoc.Selection.GetElementIds()
    choisies = chercher_parois(DB, doc, ids) if ids.Count else []
    if choisies:
        lues = [(e, lire_paroi(DB, doc, e, options)) for e in choisies]
        montrer_selection(sortie, [(e, f) for e, f in lues if f], reperes)
        return

    elements = chercher_parois(DB, doc)
    if not elements:
        forms.alert("Aucun mur ni dalle dans cette maquette. Si la structure est un lien, ouvre directement son fichier.")
        return
    maquette = re.sub(r"\.rvt$", "", doc.Title, flags=re.IGNORECASE)
    chemin = forms.save_file(file_ext="json", default_name="trous-{0}.json".format(re.sub(r'[\\/:*?"<>|]', "_", maquette)))
    if not chemin:
        return

    parois = []
    with forms.ProgressBar(title="Lecture des parois : {value} sur {max_value}", cancellable=True, step=20) as barre:
        for rang, element in enumerate(elements):
            if barre.cancelled:
                forms.alert("Arrêté : aucun fichier écrit.")
                return
            fiche = lire_paroi(DB, doc, element, options)
            if fiche:
                parois.append((numero(element.Id), fiche))
            barre.update_progress(rang + 1, len(elements))

    try:
        tableau = ecrire(chemin, maquette, doc.Application.VersionNumber, reperes, parois)
    except (IOError, OSError) as e:
        forms.alert("Écriture impossible. Si le fichier .csv est ouvert dans Excel, ferme-le, puis relance.\n\n{0}".format(e))
        return
    trous = sum(len(f.get("trous", [])) for _, f in parois)
    sortie.print_md("## {0} trous dans {1} parois".format(trous, len(parois)))
    print("À donner à Claude, avec le rapport de clash : {0}".format(chemin))
    print("Même liste, à ouvrir dans Excel : {0}".format(tableau))
    non_lues = [(i, f) for i, f in parois if "non_lu" in f]
    if non_lues:
        print("\n{0} paroi(s) non contrôlée(s) :".format(len(non_lues)))
        for i, f in non_lues[:50]:
            print("  {0} ({1}) : {2}".format(i, f["type"], f["non_lu"]))
        if len(non_lues) > 50:
            print("  ... et {0} autres, notées dans le fichier.".format(len(non_lues) - 50))


if __name__ == "__main__":
    main()
