# CTA BIOXPERT — mise à jour famille

Famille régénérée sous Revit 2024 : `CTA BIOXPERT.rfa` (33 types).

## Règles appliquées

1. Dimensions générales = caisson de `SELECTION CTA.pdf` (Largeur × Hauteur × Longueur).
2. Registres exclus du caisson : +200 mm de longueur par registre de bout ; +200 mm de hauteur si au moins un registre de toiture.
3. Extracteurs : brides 60 mm, sans registre 200 mm, 2 portes, pas d'hydraulique.
4. Faces de raccordement d'après `BIOXPERT-DETAIL CTA.pdf`. Orifices proportionnés au caisson, pas aux sections de registre de la fiche.
5. Portes, dormants et coffret réduits ; extracteurs proportionnés à la hauteur du caisson.
6. Piquages EG / EC côté accès, au droit de la batterie. DN 65 eau glacée, DN 32 condensats.

## Régénération locale

```
python rapport/generer_variantes_bioexpert_c.py
dotnet build revit/CtaFamille.csproj -c Release
```

Puis, dans Revit 2024, l'add-in `CtaFamille` lit `revit/bin/job.txt` :

- construction de la référence : gabarit Metric Mechanical Equipment, fichier de sortie, journal ;
- types : `VARIANTES_MULTI` puis `VARIANTES_APPEND` avec `variantes_bioexpert_c.json`.

## À confirmer

- Toiture : +200 mm en hauteur, une seule fois s'il y a au moins un registre de toiture. Le texte demandait +200 mm de longueur par registre.
- Bouts sans registre : réservation géométrique de 60 mm conservée pour la stabilité Revit. Elle est hors cote générale, mais elle entre dans la longueur hors-tout du modèle.
- CTA 03 : reprise et air neuf arrivent tous deux en bout. La famille n'a qu'une ouverture de bout, commune aux deux flux.
- Portes et coffret : face Y+ pour tous les types. Le détail place parfois les portes sur l'autre face longue.
- Diamètres EG / condensats absents du détail : DN 65 et DN 32 conservés.
- Sélection actuelle : CTA 04 présent, pas de RE 05.
- Remarque 1 450 mm du détail : largeurs de fiche conservées, sans réduction ni hausse de hauteur.
- Cotes d'orifice : le détail n'est pas coté. Les sections sont des ratios du caisson.
