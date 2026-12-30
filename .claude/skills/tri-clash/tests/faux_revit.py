# -*- coding: utf-8 -*-
"""Imitation minimale de Revit et de pyRevit, pour essayer le script sans Revit. Marche aussi sous IronPython 2.7.

Elle vérifie notre logique, pas le comportement de Revit : seul un essai dans Revit le fait.
"""
from __future__ import division, print_function, unicode_literals

import math
import sys
import types

PIED = 0.3048


class XYZ(object):
    def __init__(self, x, y, z):
        self.X, self.Y, self.Z = x, y, z


class Objet(object):
    def __init__(self, **k):
        self.__dict__.update(k)


class Collection(list):
    Count = property(len)


class Ligne(object):
    def __init__(self, *points):
        self.points = points

    def Tessellate(self):
        return self.points


class PlanarFace(Objet):
    def GetEdgesAsCurveLoops(self):
        return self.boucles


class CylindricalFace(Objet):
    pass


class Solid(Objet):
    Volume = 1.0


class GeometryInstance(Objet):
    def GetInstanceGeometry(self):
        return self.contenu


class Options(object):
    pass


def boucle(points):
    points = [XYZ(*(v / PIED for v in p)) for p in points]
    return [Ligne(p, points[(i + 1) % len(points)]) for i, p in enumerate(points)]


def cercle(u, v, rayon, n=24):
    """En deux arcs, comme Revit."""
    return [(u + rayon * math.cos(2 * math.pi * i / n), v + rayon * math.sin(2 * math.pi * i / n)) for i in range(n)]


def rectangle(u, v, largeur, hauteur):
    return [(u, v), (u + largeur, v), (u + largeur, v + hauteur), (u, v + hauteur)]


def plaque(contour, trous=(), borgnes=(), epaisseur=0.2, placer=None, volume=True):
    """Solide plat. contour et trous sont en (u, v) ; placer(u, v, w) donne le point de la maquette, en mètres."""
    placer = placer or (lambda u, v, w: (u, w, v))  # mur le long de X
    o = placer(0, 0, 0)
    n = [b - a for a, b in zip(o, placer(0, 0, 1))]

    def face(w, sens, interieurs):
        boucles = [boucle([placer(u, v, w) for u, v in c]) for c in interieurs + [contour]]  # ordre quelconque
        largeur = max(u for u, _ in contour) - min(u for u, _ in contour)
        hauteur = max(v for _, v in contour) - min(v for _, v in contour)
        return PlanarFace(FaceNormal=XYZ(*(sens * v for v in n)), Area=largeur * hauteur / PIED ** 2, boucles=boucles)
    a, b = placer(contour[0][0], contour[0][1], 0), placer(contour[1][0], contour[1][1], 0)
    d = [y - x for x, y in zip(a, b)]
    longueur = math.sqrt(sum(v * v for v in d))
    normale_chant = (n[1] * d[2] - n[2] * d[1], n[2] * d[0] - n[0] * d[2], n[0] * d[1] - n[1] * d[0])
    chant = PlanarFace(FaceNormal=XYZ(*(v / longueur for v in normale_chant)), Area=longueur * epaisseur / PIED ** 2,
                       boucles=[boucle([placer(contour[0][0], contour[0][1], w) for w in (0, epaisseur)]
                                       + [placer(contour[1][0], contour[1][1], w) for w in (epaisseur, 0)])])
    tuyau = CylindricalFace(Area=0.1)
    return Solid(Faces=[chant, tuyau, face(0, -1, list(trous)), face(epaisseur, 1, list(trous) + list(borgnes))])


class Element(object):
    def __init__(self, ident, nom, categorie, geometrie, niveau=1):
        self.Id = Objet(IntegerValue=ident)
        self.Name, self.Category, self.LevelId = nom, Objet(Name=categorie), niveau
        self.geometrie = geometrie

    def get_Geometry(self, options):
        if isinstance(self.geometrie, Exception):
            raise self.geometrie
        return self.geometrie


class Maquette(object):
    IsFamilyDocument = False
    Application = Objet(VersionNumber="2024")

    def __init__(self, titre, elements, angle=0.0, decalage=(0.0, 0.0, 0.0)):
        """elements : {catégorie Revit: [éléments]}. angle et decalage : passage aux coordonnées partagées, en mètres."""
        self.Title, self.elements = titre, elements
        c, s = math.cos(angle), math.sin(angle)

        def position(p):
            return Objet(EastWest=decalage[0] / PIED + p.X * c - p.Y * s,
                         NorthSouth=decalage[1] / PIED + p.X * s + p.Y * c, Elevation=decalage[2] / PIED + p.Z)
        self.ActiveProjectLocation = Objet(GetProjectPosition=position)

    def GetElement(self, ident):
        return Objet(Name="RDC", ProjectElevation=0.0) if ident == 1 else None


class FilteredElementCollector(object):
    def __init__(self, doc, ids=None):
        self.doc, self.ids = doc, ids

    def OfCategory(self, categorie):
        self.trouves = [e for e in self.doc.elements.get(categorie, []) if self.ids is None or e.Id in self.ids]
        return self

    def WhereElementIsNotElementType(self):
        return self.trouves


class Barre(object):
    cancelled = False

    def __init__(self, **k):
        k["title"].format(value=1, max_value=2)

    def __enter__(self):
        return self

    def __exit__(self, *erreur):
        return False

    def update_progress(self, valeur, maximum):
        assert 0 < valeur <= maximum


class Sortie(object):
    def __init__(self):
        self.textes, self.tables = [], []

    def print_md(self, texte):
        self.textes.append(texte)

    def print_table(self, table_data, columns=None, title=""):
        assert all(len(l) == len(columns) for l in table_data)
        self.tables.append(table_data)

    def linkify(self, ident):
        return "<{0}>".format(ident.IntegerValue)


def installer(doc, selection=(), chemin=None):
    """Remplace le module pyrevit. Renvoie (fenêtre de sortie, messages affichés)."""
    sortie, messages = Sortie(), []
    categories = Objet(**dict((n, n) for n in ("OST_Walls", "OST_Floors", "OST_StructuralFoundation", "OST_Roofs")))
    module = types.ModuleType(str("pyrevit"))
    module.DB = Objet(XYZ=XYZ, PlanarFace=PlanarFace, Solid=Solid, GeometryInstance=GeometryInstance, Options=Options,
                      ViewDetailLevel=Objet(Fine=3), BuiltInCategory=categories,
                      FilteredElementCollector=FilteredElementCollector,
                      BasePoint=Objet(GetProjectBasePoint=lambda d: Objet(Position=XYZ(0.0, 0.0, 0.0))))
    module.forms = Objet(alert=messages.append, ProgressBar=Barre, save_file=lambda file_ext, default_name: chemin)
    module.revit = Objet(doc=doc, uidoc=Objet(Selection=Objet(GetElementIds=lambda: Collection(e.Id for e in selection))))
    module.script = Objet(get_output=lambda: sortie)
    sys.modules["pyrevit"] = module
    return sortie, messages


def maquette_exemple(angle=0.0, decalage=(0.0, 0.0, 0.0)):
    """Un voile percé de deux trous, un voile plein, une dalle avec trémie, une paroi courbe, une illisible, un mur-rideau."""
    percer = plaque(rectangle(0, 0, 8, 4), [rectangle(1, 2.6, 0.8, 0.5), cercle(5, 3, 0.1)], [rectangle(6.5, 1, 0.3, 0.3)])
    dalle = plaque(rectangle(0, 0, 10, 6), [rectangle(2, 2, 0.4, 1.2)], epaisseur=0.25, placer=lambda u, v, w: (u, v, w + 4))
    murs = [Element(101, "Voile 20", "Murs", [percer]), Element(102, "Voile 20", "Murs", [plaque(rectangle(0, 0, 5, 4))]),
            Element(103, "Voile courbe", "Murs", [Solid(Faces=[CylindricalFace(Area=500.0)])]),
            Element(104, "Voile abîmé", "Murs", ValueError("géométrie")), Element(105, "Mur-rideau", "Murs", [])]
    sols = [Element(201, "Dalle 25", "Sols", [GeometryInstance(contenu=[dalle])], niveau=None)]
    return Maquette("PRJ_STR_R12.rvt", {"OST_Walls": murs, "OST_Floors": sols}, angle, decalage)
