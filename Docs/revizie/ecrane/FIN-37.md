# FIN-37 — Balanță de verificare (`/finante/rapoarte/balanta`)

Fișiere FE: [TrialBalancePage.tsx](../../../src/Web/erp-web/src/finance/TrialBalancePage.tsx). BE: modulul Finanțe ([Erp.Finance.Application](../../../src/Modules/Finance/Erp.Finance.Application/)).

## Analiză

- Ecranul „Balanță de verificare”.
- BE: verificat accesul — citirile după Id filtrează pe firma din antet (`CompanyId = @CompanyId`), comenzile primesc firma din context (`ICurrentContext.CompanyId`), concurență prin `RowVersion`, mesajele de eroare în română.
- Defectele găsite sunt pe ecran (vezi mai jos).

## Corecții și îmbunătățiri

- [x] FE: erorile de încărcare cu `LoadError` și „Reîncearcă” (înainte text simplu, fără reîncercare).
- [x] FE: data implicită „azi” / luna curentă pe ora României (`todayIso`), nu ziua UTC (între 00:00 și 03:00 propunea ziua anterioară).
- [x] FE: importurile nefolosite eliminate.

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate pentru acest ecran; contractul OpenAPI nu se schimbă.
