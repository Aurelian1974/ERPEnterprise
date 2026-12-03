# FIN-29 — Planuri alternative (`/finante/contabilitate/planuri-alternative`)

Fișiere FE: [AltChartsPage.tsx](../../../src/Web/erp-web/src/finance/AltChartsPage.tsx). BE: modulul Finanțe ([Erp.Finance.Application](../../../src/Modules/Finance/Erp.Finance.Application/)).

## Analiză

- Ecranul „Planuri alternative”.
- BE: verificat accesul — citirile după Id filtrează pe firma din antet (`CompanyId = @CompanyId`), comenzile primesc firma din context (`ICurrentContext.CompanyId`), concurență prin `RowVersion`, mesajele de eroare în română.
- Planurile alternative, regulile de mapare și balanța de grup sunt la nivelul grupului (planul are lista firmelor), sub `Fin.Chart.Manage`; procedurile lor nu filtrează pe firma din antet prin construcție. Rămâne așa.
- Defectele găsite sunt pe ecran (vezi mai jos).

## Corecții și îmbunătățiri

- [x] FE: erorile de încărcare cu `LoadError` și „Reîncearcă” (înainte text simplu, fără reîncercare).
- [x] FE: acțiunile pe server rulează una câte una (`useExclusive`): un dublu clic nu mai trimite două cereri.

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate pentru acest ecran; contractul OpenAPI nu se schimbă.
