# ACH-11 — Aviz de însoțire (detaliu) (`/achizitii/receptii/avize/:id`)

Fișiere FE: [DeliveryNotePage.tsx](../../../src/Web/erp-web/src/purchasing/DeliveryNotePage.tsx). BE: modulul Achiziții ([Erp.Purchasing.Application](../../../src/Modules/Purchasing/Erp.Purchasing.Application/)).

## Analiză

- Ecranul „Aviz de însoțire (detaliu)”.
- BE: verificat accesul — citirile după Id filtrează pe firma din antet (`CompanyId = @CompanyId`), comenzile primesc firma din context (`ICurrentContext.CompanyId`), concurență prin `RowVersion`, mesajele de eroare în română.
- Defectele găsite sunt pe ecran (vezi mai jos).

## Corecții și îmbunătățiri

- [x] FE: erorile de încărcare cu `LoadError` și „Reîncearcă” (înainte text simplu, fără reîncercare).
- [x] FE: acțiunile pe server rulează una câte una (garda `running` lângă starea „ocupat”, care se aplică abia la următoarea randare): un dublu clic nu mai trimite două cereri.

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate pentru acest ecran; contractul OpenAPI nu se schimbă.
