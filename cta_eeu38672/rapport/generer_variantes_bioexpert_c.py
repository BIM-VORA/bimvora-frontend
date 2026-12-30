# -*- coding: utf-8 -*-
"""Catalogue BIO-EXPERT pour CTA BIOXPERT.rfa.

Sources :
  - SELECTION CTA.pdf : cotes réelles du caisson (Largeur x Hauteur x Longueur).
  - BIOXPERT-DETAIL CTA.pdf : sens d'air, face des raccordements, portes, orifices EG.

Règles :
  - Les dimensions générales = caisson de la fiche (registres exclus).
  - Faces de raccordement : BIOXPERT-DETAIL CTA.pdf.
  - Cotes des registres, brides, piquages et ouvertures : DXF de chaque unité.
    Cadre extérieur mesuré sur le plan et l'élévation ; bride 38 mm ; section libre = cadre − 76 mm.
  - Registre de bout CTA : 180 mm. Bride d'extracteur : 30 mm.
  - Registre de toiture CTA : 180 mm. Bride de toiture extracteur : 60 mm.
  - Extracteurs : 2 portes, pas d'hydraulique.
"""
from __future__ import annotations

import json
import re
from pathlib import Path

import pymupdf

PDF_SEL = Path(
    r"C:\Users\derra\AppData\Local\Cursor\AgentStores"
    r"\cursor_agent_stores\bc-7b7d4aec-437e-44a3-aa7c-806430626950"
    r"\files\uploads\SELECTION CTA.pdf"
)
OUT_JSON = Path(r"C:\Users\derra\Desktop\bim-lab\cta_eeu38672\revit\variantes_bioexpert_c.json")
OUT_TABLE = Path(r"C:\Users\derra\Desktop\bim-lab\cta_eeu38672\rapport\tableau_cotes_bioxpert.md")

REG = 180.0
MINI = 60.0
CHASSIS = 140.0
BRIDE_EXT = 30.0
H_TOIT_CTA = 180.0
H_TOIT_EXT = 60.0
BRIDE = 38.0

# Face de raccordement d'après BIOXPERT-DETAIL CTA.pdf
# bout = extrémité ; toit = toiture ; None = absent
TOPO = {
    "CTA 01": dict(rep="toit", an="toit", sou="toit", ext_in=None),
    "CTA 02": dict(rep="toit", an="toit", sou="toit", ext_in=None),
    "CTA 03": dict(rep="bout", an="bout", sou="bout", ext_in=None),
    "CTA 04": dict(rep="toit", an="toit", sou="toit", ext_in=None),
    "CTA 05": dict(rep="toit", an="toit", sou="toit", ext_in=None),
    "CTA 06": dict(rep="toit", an="toit", sou="toit", ext_in=None),
    "CTA 07": dict(rep="toit", an="toit", sou="toit", ext_in=None),
    "CTA 08": dict(rep="bout", an="toit", sou="bout", ext_in=None),
    "CTA 09": dict(rep="bout", an="toit", sou="bout", ext_in=None),
    "CTA Air Neuf 01": dict(rep=None, an="toit", sou="toit", ext_in=None),
    "CTA Air Neuf 02": dict(rep=None, an="bout", sou="bout", ext_in=None),
    "CTA Air Neuf 03": dict(rep=None, an="toit", sou="toit", ext_in=None),
    "CTA 12": dict(rep="toit", an="bout", sou="toit", ext_in=None),
    "CTA 13": dict(rep="toit", an="bout", sou="bout", ext_in=None),
    "CTA 14": dict(rep="toit", an="bout", sou="toit", ext_in=None),
    "CTA 15": dict(rep="toit", an="bout", sou="toit", ext_in=None),
    "CTA 16 TAN": dict(rep=None, an="bout", sou="toit", ext_in=None),
    "CTA 17": dict(rep="toit", an="bout", sou="toit", ext_in=None),
    "Extracteur 01": dict(rep=None, an=None, sou=None, ext_in="bout", ext_out="bout"),
    "Extracteur 02": dict(rep=None, an=None, sou=None, ext_in="bout", ext_out="bout"),
    "Extracteur 03": dict(rep=None, an=None, sou=None, ext_in="bout", ext_out="bout"),
    "Extracteur 04": dict(rep=None, an=None, sou=None, ext_in="bout", ext_out="bout"),
    "Extracteur 05": dict(rep=None, an=None, sou=None, ext_in="bout", ext_out="bout"),
    "Extracteur 06": dict(rep=None, an=None, sou=None, ext_in="bout", ext_out="toit"),
    "Extracteur 07": dict(rep=None, an=None, sou=None, ext_in="bout", ext_out="bout"),
    "Extracteur 08": dict(rep=None, an=None, sou=None, ext_in="bout", ext_out="bout"),
    "Extracteur 09": dict(rep=None, an=None, sou=None, ext_in="bout", ext_out="bout"),
    "Extracteur 12": dict(rep=None, an=None, sou=None, ext_in="bout", ext_out="bout"),
    "Extracteur 13": dict(rep=None, an=None, sou=None, ext_in="bout", ext_out="toit"),
    "Extracteur 14": dict(rep=None, an=None, sou=None, ext_in="bout", ext_out="toit"),
    "Extracteur 15": dict(rep=None, an=None, sou=None, ext_in="bout", ext_out="bout"),
    "Extracteur 16": dict(rep=None, an=None, sou=None, ext_in="toit", ext_out="bout"),
    "Extracteur 17": dict(rep=None, an=None, sou=None, ext_in="toit", ext_out="bout"),
}


def clamp(v, lo, hi):
    return max(lo, min(hi, v))


def yn(flag):
    return 1.0 if flag else 0.0


def classer(label: str):
    lab = re.sub(r"\s+", " ", label.strip())
    if re.match(r"(?i)CTA\s+AN\s+(\d+)", lab) or re.match(r"(?i)AN\s+(\d+)", lab):
        n = int(re.search(r"(\d+)", lab).group(1))
        return "an", f"CTA Air Neuf {n:02d}"
    if re.search(r"(?i)\bTAN\b", lab):
        n = int(re.search(r"(\d+)", lab).group(1))
        return "tan", f"CTA {n:02d} TAN"
    if re.match(r"(?i)EXT\s+(\d+)", lab):
        n = int(re.search(r"(\d+)", lab).group(1))
        return "ext", f"Extracteur {n:02d}"
    m = re.match(r"(?i)CTA\s+(\d+)", lab)
    if m:
        return "cta", f"CTA {int(m.group(1)):02d}"
    return "autre", lab


def lire_fiches():
    doc = pymupdf.open(str(PDF_SEL))
    text = "\n".join(p.get_text() for p in doc)
    pat = re.compile(r"CTA\s+(\d+)x(\d+)\s*:\s*(B\d+)\s+([^\n]+)", re.I)
    ms = list(pat.finditer(text))
    fiches = []
    seen = set()
    for i, m in enumerate(ms):
        body = text[m.start() : (ms[i + 1].start() if i + 1 < len(ms) else len(text))]
        dims = re.search(
            r"Dimensions Approximatives \(Largeur x Hauteur x Longueur\):\s*"
            r"([0-9.,]+)x([0-9.,]+)x([0-9.,]+)",
            body,
            re.I,
        )
        if not dims:
            continue
        label = re.sub(r"\s+", " ", m.group(4)).strip()
        cat, type_name = classer(label)
        if type_name in seen:
            continue
        seen.add(type_name)
        poids = re.search(r"Poids Approximatif:\s*([0-9.,]+)", body, re.I)
        modules = re.search(r"N[ºo°]?\s*Modules:\s*(\d+)", body, re.I)
        froid = re.search(r"Froid\s+(\d+[.,]?\d*)", body)
        elec = re.search(r"Électrique\s+(\d+[.,]?\d*)", body)
        fiches.append(
            {
                "id": m.group(3),
                "label": label,
                "cat": cat,
                "type_name": type_name,
                "largeur": float(dims.group(1).replace(",", ".")),
                "hauteur_fiche": float(dims.group(2).replace(",", ".")),
                "longueur_fiche": float(dims.group(3).replace(",", ".")),
                "masse_kg": float(poids.group(1).replace(",", ".")) if poids else None,
                "modules": int(modules.group(1)) if modules else None,
                "froid_kW": float(froid.group(1).replace(",", ".")) if froid else None,
                "elec_kW": float(elec.group(1).replace(",", ".")) if elec else None,
                "nom_commercial": f"TKM50HE-PLUS {m.group(1)}x{m.group(2)}",
            }
        )
    return fiches


# Cotes DXF, cadre extérieur en mm.
# toit = (longueur, largeur) du registre de toiture
# bout = (largeur, hauteur) du piquage de bout
# ret = retrait du cadre extérieur depuis la face du caisson
COTES = {
    "CTA 01": dict(toit=(751, 1876), ret=52),
    "CTA 02": dict(toit=(421, 1876), ret=67),
    "CTA 03": dict(bout=(876, 421)),
    "CTA 04": dict(toit=(421, 876), ret=67),
    "CTA 05": dict(toit=(586, 1876), ret=60),
    "CTA 06": dict(toit=(421, 1276), ret=67),
    "CTA 07": dict(toit=(421, 476), ret=67),
    "CTA 08": dict(toit=(421, 1076), ret=67, bout=(776, 586)),
    "CTA 09": dict(toit=(421, 476), ret=67, bout=(476, 421)),
    "CTA Air Neuf 01": dict(toit=(586, 1076), ret=60),
    "CTA Air Neuf 02": dict(bout=(776, 586)),
    "CTA 12": dict(toit=(586, 1676), ret=60, bout=(1276, 751)),
    "CTA 13": dict(toit=(586, 1476), ret=60, bout=(1076, 916)),
    "CTA 14": dict(toit=(421, 1676), ret=67, bout=(876, 751)),
    "CTA 15": dict(toit=(421, 1076), ret=67, bout=(676, 586)),
    "CTA 16 TAN": dict(toit=(586, 776), ret=60, bout=(676, 751)),
    "CTA 17": dict(toit=(586, 1476), ret=60, bout=(1076, 751)),
    "CTA Air Neuf 03": dict(toit=(421, 1876), ret=67),
    "Extracteur 01": dict(bout=(1058, 554)),
    "Extracteur 02": dict(bout=(776, 407)),
    "Extracteur 03": dict(bout=(526, 305)),
    "Extracteur 04": dict(bout=(526, 305)),
    "Extracteur 05": dict(bout=(1058, 385)),
    "Extracteur 06": dict(bout=(563, 362), toit=(305, 711), ret_s=125),
    "Extracteur 07": dict(bout=(483, 305)),
    "Extracteur 08": dict(bout=(711, 374)),
    "Extracteur 09": dict(bout=(483, 305)),
    "Extracteur 12": dict(bout=(1058, 385)),
    "Extracteur 13": dict(bout=(1058, 362), toit=(330, 1202), ret_s=162),
    "Extracteur 14": dict(bout=(758, 383), toit=(332, 874), ret_s=136),
    "Extracteur 15": dict(bout=(526, 330)),
    "Extracteur 16": dict(bout=(776, 1079), toit=(563, 1206), ret=71),
    "Extracteur 17": dict(bout=(1058, 341), toit=(547, 1206), ret=54),
}


def libre(ext):
    return ext - 2 * BRIDE


def portes_cta(longueur, reg_e, n_portes, jeu_coffret):
    """Portes sur la face d'accès. Le coffret se loge entre la porte 2 et la porte 3."""
    corps0 = reg_e
    usable = longueur
    if n_portes == 4:
        w = clamp(0.085 * longueur, 380, 520)
        gaps = [0.06, 0.28, 0.54, 0.76]
    else:
        w = clamp(0.10 * longueur, 380, 540)
        gaps = [0.08, 0.36, 0.68]
    mini = [80.0, jeu_coffret, 80.0]
    pos = []
    for i, g in enumerate(gaps):
        p = corps0 + g * usable
        if pos:
            besoin = pos[-1] + w + mini[min(i - 1, 2)]
            if p < besoin:
                p = besoin
        pos.append(p)
    if pos[-1] + w > corps0 + longueur - 80:
        pos[-1] = corps0 + longueur - w - 80
    # Recaler la porte 3 si le coffret ne tient pas entre 2 et 3.
    if len(pos) >= 3 and pos[2] < pos[1] + w + jeu_coffret:
        pos[2] = pos[1] + w + jeu_coffret
        if pos[2] + w > corps0 + longueur - 80:
            pos[2] = corps0 + longueur - w - 80
    while len(pos) < 4:
        pos.append(pos[-1])
    if n_portes == 4 and pos[3] < pos[2] + w + 80:
        pos[3] = min(pos[2] + w + 80, corps0 + longueur - w - 80)
    widths = [w, w, w, w]
    return pos, widths


def portes_ext(longueur, reg_e, jeu_coffret):
    """Deux portes visibles. Les plans 3 et 4 restent après la porte 2 pour loger le coffret."""
    w = clamp(0.20 * longueur, 260, 420)
    p1 = reg_e + max(80.0, 0.10 * longueur)
    p2 = reg_e + max(p1 - reg_e + w + 120.0, 0.52 * longueur)
    if p2 + w + jeu_coffret > reg_e + longueur - 40:
        p2 = reg_e + longueur - w - jeu_coffret - 40
    p3 = p2 + w + jeu_coffret
    return [p1, p2, p3, p3], [w, w, w, w]


def variante(f):
    topo = TOPO[f["type_name"]]
    cat = f["cat"]
    largeur = f["largeur"]
    h_fiche = f["hauteur_fiche"]
    corps = f["longueur_fiche"]
    h_corps = max(480.0, h_fiche - CHASSIS)

    if cat == "ext":
        ext_in = topo.get("ext_in")
        ext_out = topo.get("ext_out")
        rep_bout = ext_in == "bout"
        rep_toit = ext_in == "toit"
        an_bout = False
        an_toit = False
        sou_bout = ext_out == "bout"
        sou_toit = ext_out == "toit"
        # brides, pas registres 200
        reg_e = BRIDE_EXT if rep_bout else MINI
        reg_s = BRIDE_EXT if sou_bout else MINI
        h_toit = H_TOIT_EXT if (rep_toit or sou_toit) else MINI
    else:
        rep_bout = topo.get("rep") == "bout"
        rep_toit = topo.get("rep") == "toit"
        an_bout = topo.get("an") == "bout"
        an_toit = topo.get("an") == "toit"
        sou_bout = topo.get("sou") == "bout"
        sou_toit = topo.get("sou") == "toit"
        reg_e = REG if (rep_bout or an_bout) else MINI
        reg_s = REG if sou_bout else MINI
        h_toit = H_TOIT_CTA if (rep_toit or an_toit or sou_toit) else MINI

    cote = COTES[f["type_name"]]
    if "bout" in cote:
        ouv_l = libre(cote["bout"][0])
        ouv_h = libre(cote["bout"][1])
    else:
        ouv_l = min(largeur - 200, 400)
        ouv_h = min(h_corps - 160, 280)
    if "toit" in cote:
        toit_l = libre(cote["toit"][0])
        toit_w = libre(cote["toit"][1])
    else:
        toit_l = 300
        toit_w = min(largeur - 180, 400)
    if ouv_l < 180 or ouv_h < 160 or toit_l < 150 or toit_w < 150:
        raise SystemExit(f"cote trop petite {f['type_name']} {ouv_l}x{ouv_h} toit {toit_l}x{toit_w}")
    if ouv_l > largeur - 80 or ouv_h > h_corps - 40:
        raise SystemExit(f"ouverture hors caisson {f['type_name']} {ouv_l}x{ouv_h} dans {largeur}x{h_corps}")
    if toit_w > largeur - 40:
        raise SystemExit(f"toiture hors caisson {f['type_name']} {toit_w} > {largeur}")

    # modules
    m1 = round(corps * 0.36, 1)
    m2 = round(corps * 0.38, 1)
    m3 = round(corps - m1 - m2, 1)

    long_ht = corps + reg_e + reg_s
    haut_ht = h_fiche + (h_toit if h_toit > MINI else 0.0)
    # Extracteurs à rejet ou extraction en toiture : bride 60 mm au-dessus du caisson.
    if cat == "ext" and h_toit > MINI - 0.1 and (rep_toit or sou_toit):
        haut_ht = h_fiche + h_toit

    # Position = début de la section libre, depuis la face de reprise du modèle.
    x0 = reg_e
    ret_e = float(cote.get("ret", 60))
    ret_s = float(cote.get("ret_s", cote.get("ret", 60)))
    pos_rep_toit = x0 + ret_e + BRIDE
    pos_an = x0 + ret_e + BRIDE
    pos_sou_toit = x0 + corps - ret_s - (toit_l + 2 * BRIDE) + BRIDE
    # Un registre commun = un seul volume. Les deux drapeaux restent vrais pour
    # les connecteurs ; la famille masque le solide de reprise superposé.
    commun_toit = cat != "ext" and rep_toit and an_toit
    commun_bout = cat != "ext" and rep_bout and an_bout
    an_toit_visible = an_toit

    bat_c = x0 + corps * 0.28
    if cat == "ext":
        cadre = 16.0 if h_corps < 700 else 20.0
        hublot = clamp(0.22 * h_corps, 90, 160)
        coff_l = clamp(0.18 * h_corps, 120, 180)
        coff_h = clamp(0.16 * h_corps, 100, 150)
        coff_p = 90.0
        pos, widths = portes_ext(corps, reg_e, coff_l + 2 * cadre + 30)
        n_vis_3 = 0.0
        n_vis_4 = 0.0
    else:
        n_portes = 4 if corps >= 5000 else 3
        cadre = 25.0
        hublot = clamp(0.16 * h_corps, 140, 200)
        coff_l = clamp(0.14 * h_corps, 180, 240)
        coff_h = clamp(0.13 * h_corps, 150, 200)
        coff_p = 110.0
        pos, widths = portes_cta(corps, reg_e, n_portes, coff_l + 2 * cadre + 30)
        n_vis_3 = 1.0
        n_vis_4 = 1.0 if n_portes == 4 else 0.0

    # piquages EG/EC : côté accès, au droit de la batterie froide (détail « Orifices EG »)
    pos_piq = bat_c + 40
    z_dep = CHASSIS + 0.72 * h_corps
    z_ret = CHASSIS + 0.32 * h_corps
    z_cond = CHASSIS + 0.12 * h_corps

    ouv_entree = rep_bout or an_bout
    params = {
        "Longueur_Registre": round(reg_s, 1),
        "Longueur_Registre_Entree": round(reg_e, 1),
        "Longueur_M1": m1,
        "Longueur_M2": m2,
        "Longueur_M3": m3,
        "Largeur": largeur,
        "Hauteur": round(h_corps, 1),
        "Hauteur_Chassis": CHASSIS,
        "Largeur_Ouverture": round(ouv_l, 1),
        "Hauteur_Ouverture": round(ouv_h, 1),
        "Longueur_Registre_AN": round(toit_l, 1),
        "Largeur_Registre_AN": round(toit_w, 1),
        "Hauteur_Registre_AN": round(h_toit, 1),
        "Position_Registre_AN": round(pos_an, 1),
        "Longueur_Reprise_Toit": round(toit_l, 1),
        "Largeur_Reprise_Toit": round(toit_w, 1),
        "Position_Reprise_Toit": round(pos_rep_toit, 1),
        "Longueur_Soufflage_Toit": round(toit_l, 1),
        "Largeur_Soufflage_Toit": round(toit_w, 1),
        "Position_Soufflage_Toit": round(pos_sou_toit, 1),
        "Position_Porte_1": round(pos[0], 1),
        "Position_Porte_2": round(pos[1], 1),
        "Position_Porte_3": round(pos[2], 1),
        "Position_Porte_4": round(pos[3], 1),
        "Largeur_Porte_1": round(widths[0], 1),
        "Largeur_Porte_2": round(widths[1], 1),
        "Largeur_Porte_3": round(widths[2], 1),
        "Largeur_Porte_4": round(widths[3], 1),
        "Cadre_Porte": cadre,
        "Jeu_Porte": 20.0,
        "Taille_Hublot": round(hublot, 1),
        "Largeur_Coffret": round(coff_l, 1),
        "Hauteur_Coffret": round(coff_h, 1),
        "Profondeur_Coffret": coff_p,
        "Position_Coffret": round(0.42 * h_corps, 1),
        "Largeur_Interrupteur": 80.0 if cat == "ext" else 90.0,
        "Hauteur_Interrupteur": 100.0 if cat == "ext" else 110.0,
        "Position_Interrupteur": round(0.38 * h_corps, 1),
        "Position_Filtre_B": round(x0 + corps * 0.12, 1),
        "Position_Batterie_C": round(bat_c, 1),
        "Position_Separateur": round(x0 + corps * 0.36, 1),
        "Position_Batterie_D": round(x0 + corps * 0.48, 1),
        "Position_Ventilateur": round(x0 + corps * 0.64, 1),
        "Position_HEPA": round(x0 + corps * 0.84, 1),
        "Position_Cloison": round(x0 + corps * 0.60, 1),
        "Position_Cadre_Sortie": round(x0 + corps - 120, 1),
        "Position_Piquage": round(pos_piq, 1),
        "Hauteur_Piquage_Depart": round(z_dep, 1),
        "Hauteur_Piquage_Retour": round(z_ret, 1),
        "Hauteur_Condensats": round(z_cond, 1),
        "Largeur_Poignee": 45.0 if cat == "ext" else 50.0,
        "Hauteur_Poignee": 60.0 if cat == "ext" else 70.0,
        "Position_Poignee": 110.0 if cat == "ext" else 130.0,
        "Largeur_Charniere": 32.0 if cat == "ext" else 36.0,
        "Hauteur_Charniere": 60.0 if cat == "ext" else 70.0,
        "Afficher_Porte_3": n_vis_3,
        "Afficher_Porte_4": n_vis_4,
        "Afficher_Hydraulique": 0.0 if cat == "ext" else 1.0,
        "Afficher_Ouverture_Entree": yn(ouv_entree),
        "Afficher_Joue_Pleine_Entree": yn(not ouv_entree),
        "Afficher_Ouverture_Sortie": yn(sou_bout),
        "Afficher_Joue_Pleine_Sortie": yn(not sou_bout),
        "Afficher_Reprise_Bout": yn(rep_bout or (cat == "ext" and rep_bout)),
        "Afficher_AN_Bout": yn(an_bout),
        "Afficher_Soufflage_Bout": yn(sou_bout),
        "Afficher_Reprise_Toit": yn(rep_toit),
        "Afficher_AN_Toit": yn(an_toit_visible),
        "Afficher_Soufflage_Toit": yn(sou_toit),
        "Afficher_Entree_Bout": yn(ouv_entree),
    }

    def face(v):
        return v if v else "—"

    if cat == "ext":
        raccord = f"extrait {face(topo.get('ext_in'))} / rejeté {face(topo.get('ext_out'))}"
        registres = raccord
    else:
        morceaux = []
        if commun_toit:
            morceaux.append("1 registre toiture entrée commun reprise+air neuf, vers le bas")
        elif commun_bout:
            morceaux.append("1 registre bout entrée commun reprise+air neuf, horizontal")
        else:
            if topo.get("rep"):
                morceaux.append(f"reprise {topo.get('rep')}")
            if topo.get("an"):
                morceaux.append(f"air neuf {topo.get('an')}")
        if topo.get("sou"):
            morceaux.append(f"soufflage {topo.get('sou')}")
        if not topo.get("rep"):
            morceaux.append("pas de reprise")
        registres = " ; ".join(morceaux)
        raccord = (
            f"reprise {face(topo.get('rep'))} / "
            f"AN {face(topo.get('an'))} / "
            f"soufflage {face(topo.get('sou'))}"
        )

    return {
        "id": f["id"],
        "cta": f["type_name"],
        "categorie": cat,
        "nom_commercial": f["nom_commercial"],
        "fichier": f"CTA_{f['id']}.rfa",
        "type_name": f["type_name"],
        "largeur_ht": largeur,
        "hauteur_fiche": h_fiche,
        "longueur_fiche": corps,
        "longueur_ht": round(long_ht, 1),
        "hauteur_ht": round(haut_ht, 1),
        "raccordement": raccord,
        "registres": registres,
        "registre_commun": bool(commun_toit or commun_bout) if cat != "ext" else False,
        "modules_fiche": f["modules"],
        "masse_kg": f["masse_kg"],
        "froid_kW": f["froid_kW"],
        "elec_kW": f["elec_kW"],
        "parametres": params,
        "description": (
            f"BIO-EXPERT {f['id']} {f['type_name']} — caisson "
            f"{int(largeur)}×{int(h_fiche)}×{int(corps)} mm ; "
            f"hors tout L={int(round(long_ht))} H={int(round(haut_ht))} mm ; {registres}"
        ),
    }


def table(variants):
    lines = [
        "# CTA BIOXPERT — tableau de cotes",
        "",
        "Dimensions générales = caisson fiche TROX (SELECTION CTA.pdf).",
        "Faces de raccordement : BIOXPERT-DETAIL CTA.pdf.",
        "Cotes des registres et piquages : DXF de chaque unité. Section libre = cadre extérieur − 76 mm (bride 38 mm).",
        "Registres CTA exclus des dimensions générales : +180 mm par registre de bout, +180 mm si registre de toiture.",
        "Extracteurs : brides de bout 30 mm, bride de toiture 60 mm.",
        "Les bouts sans registre gardent une réservation géométrique de 60 mm, hors cote générale. Elle n'apparaît ni comme ouverture ni comme piquage.",
        "Registre commun : un seul volume visible. Reprise et air neuf peuvent rester deux connecteurs sur ce registre.",
        "",
        "| Type | Caisson L×l×H (mm) | HT L (mm) | HT H (mm) | Registres réels | Orifice bout L×H | Orifice toit L×l |",
        "|---|---|---:|---:|---|---|---|",
    ]
    for v in variants:
        p = v["parametres"]
        bout_on = (
            p.get("Afficher_Reprise_Bout", 0) >= 0.5
            or p.get("Afficher_AN_Bout", 0) >= 0.5
            or p.get("Afficher_Soufflage_Bout", 0) >= 0.5
            or p.get("Afficher_Entree_Bout", 0) >= 0.5
        )
        toit_on = (
            p.get("Afficher_Reprise_Toit", 0) >= 0.5
            or p.get("Afficher_AN_Toit", 0) >= 0.5
            or p.get("Afficher_Soufflage_Toit", 0) >= 0.5
        )
        orifice_bout = (
            f"{int(p['Largeur_Ouverture'])}×{int(p['Hauteur_Ouverture'])}" if bout_on else "—"
        )
        orifice_toit = (
            f"{int(p['Longueur_Registre_AN'])}×{int(p['Largeur_Registre_AN'])}" if toit_on else "—"
        )
        lines.append(
            f"| {v['type_name']} | {int(v['longueur_fiche'])}×{int(v['largeur_ht'])}×{int(v['hauteur_fiche'])} "
            f"| {int(v['longueur_ht'])} | {int(v['hauteur_ht'])} | {v.get('registres', v['raccordement'])} "
            f"| {orifice_bout} "
            f"| {orifice_toit} |"
        )
    lines.append("")
    return "\n".join(lines)


def main():
    if not PDF_SEL.exists():
        raise SystemExit(f"PDF absent : {PDF_SEL}")
    fiches = lire_fiches()
    missing = [f["type_name"] for f in fiches if f["type_name"] not in TOPO]
    extra = [k for k in TOPO if k not in {f["type_name"] for f in fiches}]
    if missing or extra:
        raise SystemExit(f"topo mismatch missing={missing} extra={extra}")
    variants = [variante(f) for f in fiches]
    OUT_JSON.write_text(json.dumps(variants, indent=2, ensure_ascii=False), encoding="utf-8")
    OUT_TABLE.write_text(table(variants), encoding="utf-8")
    print(f"{len(variants)} variantes -> {OUT_JSON}")
    for v in variants:
        p = v["parametres"]
        print(
            f"{v['id']:4} {v['type_name']:22} "
            f"caisson {v['longueur_fiche']:.0f} HT {v['longueur_ht']:.0f} "
            f"Hfiche {v['hauteur_fiche']:.0f} Hht {v['hauteur_ht']:.0f} "
            f"E{p['Longueur_Registre_Entree']:.0f}/S{p['Longueur_Registre']:.0f} "
            f"{v['raccordement']}"
        )


if __name__ == "__main__":
    main()
