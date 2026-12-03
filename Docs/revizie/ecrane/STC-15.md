# STC-15 — Preluare rezervări (`/stocuri/rezervari/preluare`)

Fișiere FE: [TakeOverPage.tsx](../../../src/Web/erp-web/src/inventory/TakeOverPage.tsx). BE: modulul Stocuri ([Erp.Inventory.Application](../../../src/Modules/Inventory/Erp.Inventory.Application/)).

## Analiză

- Preluarea rezervărilor altui document / client.
- BE: verificat accesul — procedurile de citire după Id filtrează pe firma din antet (`CompanyId = @CompanyId` în toate `inv.usp_*_Get`), iar documentele și gestiunile cer dreptul pe dimensiunile gestiunilor atinse (`DocumentAccess.Require`, `WarehouseAccess.CanSee`; o gestiune nevăzută răspunde 404). Concurență prin `RowVersion`; mesaje de eroare în română.
- Defectele găsite sunt pe ecran (vezi mai jos); niciun defect de server la revizie.

## Corecții și îmbunătățiri

- [x] FE: erorile de încărcare cu `LoadError` și „Reîncearcă” (înainte text simplu, fără reîncercare).

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori (`useExclusive.test.ts` nou).
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
