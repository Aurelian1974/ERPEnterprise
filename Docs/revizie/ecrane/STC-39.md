# STC-39 — Straturi de cost (`/stocuri/evaluare/straturi`)

Fișiere FE: [CostLayersPage.tsx](../../../src/Web/erp-web/src/inventory/CostLayersPage.tsx). BE: modulul Stocuri ([Erp.Inventory.Application](../../../src/Modules/Inventory/Erp.Inventory.Application/)).

## Analiză

- Straturile FIFO / LIFO / pe loturi ale unei variante și consumurile lor.
- BE: verificat accesul — procedurile de citire după Id filtrează pe firma din antet (`CompanyId = @CompanyId` în toate `inv.usp_*_Get`), iar documentele și gestiunile cer dreptul pe dimensiunile gestiunilor atinse (`DocumentAccess.Require`, `WarehouseAccess.CanSee`; o gestiune nevăzută răspunde 404). Concurență prin `RowVersion`; mesaje de eroare în română.
- Defectele găsite sunt pe ecran (vezi mai jos); niciun defect de server la revizie.

## Corecții și îmbunătățiri

- [x] FE: eroarea de încărcare a straturilor cu `LoadError` și „Reîncearcă” (înainte nicio afișare); eroarea căutării de variante se afișează (înainte era înghițită).

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori (`useExclusive.test.ts` nou).
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
