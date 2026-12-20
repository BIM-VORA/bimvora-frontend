# -*- coding: utf-8 -*-
import json
from pathlib import Path

src = Path(r"C:\Users\derra\Desktop\bim-lab\cta_eeu38672\revit\variantes_bioexpert_c.json")
out = Path(r"C:\Users\derra\Desktop\bim-lab\cta_eeu38672\rapport\fiches_cotes_bioxpert.md")
variants = json.loads(src.read_text(encoding="utf-8"))

lines = [
    "# CTA BIOXPERT — fiches de cotes par modèle",
    "",
    "Cotes en mm. Caisson = fiche TROX. Hors-tout Revit = caisson + registres ou brides visibles,",
    "plus une réservation de 60 mm sur un bout sans registre.",
    "",
]
for v in variants:
    p = v["parametres"]
    nportes = 4 if p["Afficher_Porte_4"] else (3 if p["Afficher_Porte_3"] else 2)
    lines += [
        f"## {v['type_name']}",
        "",
        f"- Caisson L×l×H : {int(v['longueur_fiche'])} × {int(v['largeur_ht'])} × {int(v['hauteur_fiche'])}",
        f"- Hors-tout L×H : {int(v['longueur_ht'])} × {int(v['hauteur_ht'])}",
        f"- Registre / bride entrée–sortie : {int(p['Longueur_Registre_Entree'])} / {int(p['Longueur_Registre'])}",
        f"- Hauteur registre toiture : {int(p['Hauteur_Registre_AN'])}",
        f"- Raccordements : {v['raccordement']}",
        f"- Orifice de bout L×H : {int(p['Largeur_Ouverture'])} × {int(p['Hauteur_Ouverture'])}",
        f"- Orifice de toiture L×l : {int(p['Longueur_Registre_AN'])} × {int(p['Largeur_Registre_AN'])}",
        f"- Portes : {nportes} × {int(p['Largeur_Porte_1'])} mm, dormant {int(p['Cadre_Porte'])} mm",
        f"- Coffret L×H×P : {int(p['Largeur_Coffret'])} × {int(p['Hauteur_Coffret'])} × {int(p['Profondeur_Coffret'])}",
        "",
    ]
out.write_text("\n".join(lines), encoding="utf-8")
print(out, len(variants))
