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
- types : `VARIANTES_MULTI` pour reconstruire, `VARIANTES_UPDATE` pour mettre à jour des types déjà présents, `VARIANTES_APPEND` pour ajouter les types absents. `VARIANTES_APPEND` saute les types déjà présents.

## Points de lecture

- Bouts sans registre : réservation géométrique de 60 mm conservée pour la stabilité Revit. Elle est hors cote générale et n'apparaît ni comme ouverture ni comme piquage.
- CTA 03 : un seul registre de bout à l'entrée, commun à la reprise et à l'air neuf. Les deux flux restent deux connecteurs sur ce registre.
- CTA 01, 02, 04, 05, 06, 07 : un seul registre de toiture à l'entrée, commun à la reprise et à l'air neuf. Le solide de reprise superposé est masqué.
- Connecteurs de gaine : Revit n'expose pas de paramètre Visible sur un connecteur natif. Chaque piquage est une famille imbriquée partagée, dont la visibilité suit le type. Un type ne montre que les piquages du détail. L'air neuf en bout a son propre connecteur.
- Sur un registre commun, reprise et air neuf restent deux connecteurs sur le même volume.
- Sur les CTA dont le détail place les raccordements en toiture, le DXF montre aussi un symbole de bout 376 × 421 mm, identique quelle que soit la largeur. Ce symbole n'est pas repris comme piquage.
- Portes et coffret : face Y+ pour tous les types.
- Remarque 1 450 mm du détail : largeurs de fiche conservées.
