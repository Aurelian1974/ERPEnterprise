# STC-40 — Schimbare metodă (`/stocuri/evaluare/schimbare-metoda`)

Fișiere FE: [ValuationChangePage.tsx](../../../src/Web/erp-web/src/inventory/ValuationChangePage.tsx). BE: modulul Stocuri ([Erp.Inventory.Application](../../../src/Modules/Inventory/Erp.Inventory.Application/)).

## Analiză

- Schimbarea metodei de evaluare de la începutul unei luni, cu motiv (notele explicative).
- BE: verificat accesul — procedurile de citire după Id filtrează pe firma din antet (`CompanyId = @CompanyId` în toate `inv.usp_*_Get`), iar documentele și gestiunile cer dreptul pe dimensiunile gestiunilor atinse (`DocumentAccess.Require`, `WarehouseAccess.CanSee`; o gestiune nevăzută răspunde 404). Concurență prin `RowVersion`; mesaje de eroare în română.
- Defectele găsite sunt pe ecran (vezi mai jos); niciun defect de server la revizie.

## Corecții și îmbunătățiri

- [x] FE: erorile de încărcare cu `LoadError` și „Reîncearcă” (înainte text simplu, fără reîncercare).
- [x] FE: acțiunile pe server rulează una câte una (`useExclusive`): un dublu clic pe salvare / validare nu mai trimite două cereri (de exemplu două documente).
- [x] FE: luna implicită pe ora României.
- [x] FE: eroarea căutării de variante se afișează (înainte era înghițită).

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori (`useExclusive.test.ts` nou).
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
