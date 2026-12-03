# STC-01 — Gestiuni (`/stocuri/gestiuni`)

Fișiere FE: [WarehousesPage.tsx](../../../src/Web/erp-web/src/inventory/WarehousesPage.tsx), [KeepersTab.tsx](../../../src/Web/erp-web/src/inventory/KeepersTab.tsx), [ItemStockTab.tsx](../../../src/Web/erp-web/src/inventory/ItemStockTab.tsx). BE: modulul Stocuri ([Erp.Inventory.Application](../../../src/Modules/Inventory/Erp.Inventory.Application/)).

## Analiză

- Lista gestiunilor firmei vizibile utilizatorului (dimensiunea gestiunii), fișa cu gestionarii pe perioade, setările de stoc pe articol și gestiune.
- BE: verificat accesul — procedurile de citire după Id filtrează pe firma din antet (`CompanyId = @CompanyId` în toate `inv.usp_*_Get`), iar documentele și gestiunile cer dreptul pe dimensiunile gestiunilor atinse (`DocumentAccess.Require`, `WarehouseAccess.CanSee`; o gestiune nevăzută răspunde 404). Concurență prin `RowVersion`; mesaje de eroare în română.
- Defectele găsite sunt pe ecran (vezi mai jos); niciun defect de server la revizie.

## Corecții și îmbunătățiri

- [x] FE: erorile de încărcare cu `LoadError` și „Reîncearcă” (înainte text simplu, fără reîncercare).
- [x] FE: acțiunile pe server rulează una câte una (`useExclusive`): un dublu clic pe salvare / validare nu mai trimite două cereri (de exemplu două documente).

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori (`useExclusive.test.ts` nou).
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
