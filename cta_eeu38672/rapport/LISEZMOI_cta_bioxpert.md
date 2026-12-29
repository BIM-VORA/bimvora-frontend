# CTA BIOXPERT — mise à jour famille

Famille régénérée sous Revit 2024 : `CTA BIOXPERT.rfa` (33 types).

## Règles appliquées

1. Dimensions générales = caisson de `SELECTION CTA.pdf` (Largeur × Hauteur × Longueur).
2. Faces de raccordement = `BIOXPERT-DETAIL CTA.pdf`.
3. Cotes des registres, brides, piquages et ouvertures = DXF de chaque unité. Le cadre extérieur est mesuré sur le plan et l'élévation. La bride est de 38 mm. La section libre vaut le cadre extérieur moins 76 mm.
4. Registre de bout CTA : 180 mm, hors caisson. Registre de toiture CTA : 180 mm au-dessus du caisson.
5. Extracteurs : bride de bout 30 mm, bride de toiture 60 mm, 2 portes, pas d'hydraulique.
6. Portes, dormants et coffret réduits. Piquages EG / EC côté accès, au droit de la batterie. DN 65 eau glacée, DN 32 condensats.

## Régénération locale

```
python rapport/generer_variantes_bioexpert_c.py
dotnet build revit/CtaFamille.csproj -c Release
```

Puis, dans Revit 2024, l'add-in `CtaFamille` lit `revit/bin/job.txt` :

- construction de la référence : gabarit Metric Mechanical Equipment, fichier de sortie, journal ;
- types : `VARIANTES_MULTI` puis `VARIANTES_APPEND` avec `variantes_bioexpert_c.json`.

## Points de lecture

- Bouts sans registre : réservation géométrique de 60 mm conservée pour la stabilité Revit. Elle est hors cote générale.
- CTA 03 : reprise et air neuf arrivent tous deux en bout. Le DXF dessine une ouverture de bout, reprise par la famille.
- Si le détail place reprise et air neuf en toiture, le DXF ne dessine qu'un registre à l'entrée. Les deux raccords reprennent cette cote et cet emplacement.
- Sur les CTA dont le détail place les raccordements en toiture, le DXF montre aussi un symbole de bout 376 × 421 mm, identique quelle que soit la largeur. Ce symbole n'est pas repris comme piquage.
- Portes et coffret : face Y+ pour tous les types.
- Remarque 1 450 mm du détail : largeurs de fiche conservées.
