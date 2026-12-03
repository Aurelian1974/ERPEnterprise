# ACH-08 — Recepții (NIR) (`/achizitii/receptii`)

Fișiere FE: [ReceiptsPage.tsx](../../../src/Web/erp-web/src/purchasing/ReceiptsPage.tsx). BE: modulul Achiziții ([Erp.Purchasing.Application](../../../src/Modules/Purchasing/Erp.Purchasing.Application/)).

## Analiză

- Ecranul „Recepții (NIR)”.
- BE: verificat accesul — citirile după Id filtrează pe firma din antet (`CompanyId = @CompanyId`), comenzile primesc firma din context (`ICurrentContext.CompanyId`), concurență prin `RowVersion`, mesajele de eroare în română.
- Defectele găsite sunt pe ecran (vezi mai jos).

## Corecții și îmbunătățiri

- [x] FE: data implicită „azi” / luna curentă pe ora României (`todayIso`), nu ziua UTC (între 00:00 și 03:00 propunea ziua anterioară).

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate pentru acest ecran; contractul OpenAPI nu se schimbă.
