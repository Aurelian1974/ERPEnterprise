# ACH-30 — Evaluare furnizor (detaliu) (`/achizitii/rapoarte/evaluari/:id`)

Fișiere FE: [ReportsPages.tsx](../../../src/Web/erp-web/src/purchasing/ReportsPages.tsx). BE: modulul Achiziții ([Erp.Purchasing.Application](../../../src/Modules/Purchasing/Erp.Purchasing.Application/)).

## Analiză

- Ecranul „Evaluare furnizor (detaliu)”.
- BE: verificat accesul — citirile după Id filtrează pe firma din antet (`CompanyId = @CompanyId`), comenzile primesc firma din context (`ICurrentContext.CompanyId`), concurență prin `RowVersion`, mesajele de eroare în română.
- Defectele găsite sunt pe ecran (vezi mai jos).

## Corecții și îmbunătățiri

- [x] FE: erorile de încărcare cu `LoadError` și „Reîncearcă” (înainte text simplu, fără reîncercare).
- [x] FE: acțiunile pe server rulează una câte una (garda `running` lângă starea „ocupat”, care se aplică abia la următoarea randare): un dublu clic nu mai trimite două cereri.
- [x] FE: data implicită „azi” / luna curentă pe ora României (`todayIso`), nu ziua UTC (între 00:00 și 03:00 propunea ziua anterioară).

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate pentru acest ecran; contractul OpenAPI nu se schimbă.
