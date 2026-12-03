# FIN-08 — Extras de cont (`/finante/banca/extras-de-cont`)

Fișiere FE: [BankReconcilePage.tsx](../../../src/Web/erp-web/src/finance/BankReconcilePage.tsx). BE: modulul Finanțe ([Erp.Finance.Application](../../../src/Modules/Finance/Erp.Finance.Application/)).

## Analiză

- Ecranul „Extras de cont”.
- BE: verificat accesul — citirile după Id filtrează pe firma din antet (`CompanyId = @CompanyId`), comenzile primesc firma din context (`ICurrentContext.CompanyId`), concurență prin `RowVersion`, mesajele de eroare în română.
- Defectele găsite sunt pe ecran (vezi mai jos).

## Corecții și îmbunătățiri

- [x] FE: erorile de încărcare cu `LoadError` și „Reîncearcă” (înainte text simplu, fără reîncercare).
- [x] FE: acțiunile pe server rulează una câte una (`useExclusive`): un dublu clic nu mai trimite două cereri.

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate pentru acest ecran; contractul OpenAPI nu se schimbă.
