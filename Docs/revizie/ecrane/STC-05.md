# STC-05 — Încărcări și descărcări (`/stocuri/incarcari-descarcari`)

Fișiere FE: [StockDocumentsPage.tsx](../../../src/Web/erp-web/src/inventory/StockDocumentsPage.tsx). BE: modulul Stocuri ([Erp.Inventory.Application](../../../src/Modules/Inventory/Erp.Inventory.Application/)).

## Analiză

- Bonurile de încărcare / descărcare cu motiv, cu aprobare peste prag (aprobare / respingere cu notă), validare și stornare.
- BE: verificat accesul — procedurile de citire după Id filtrează pe firma din antet (`CompanyId = @CompanyId` în toate `inv.usp_*_Get`), iar documentele și gestiunile cer dreptul pe dimensiunile gestiunilor atinse (`DocumentAccess.Require`, `WarehouseAccess.CanSee`; o gestiune nevăzută răspunde 404). Concurență prin `RowVersion`; mesaje de eroare în română.
- Defectele găsite sunt pe ecran (vezi mai jos); niciun defect de server la revizie.

## Corecții și îmbunătățiri

- [x] FE: erorile de încărcare cu `LoadError` și „Reîncearcă” (înainte text simplu, fără reîncercare).
- [x] FE: acțiunile pe server rulează una câte una (`useExclusive`): un dublu clic pe salvare / validare nu mai trimite două cereri (de exemplu două documente).
- [x] FE: data implicită „azi” pe ora României (`todayIso`), nu ziua UTC (între 00:00 și 03:00 propunea ziua anterioară).
- [x] FE: garda modificărilor nesalvate; „Validează” blocat cu modificări nesalvate.

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori (`useExclusive.test.ts` nou).
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
