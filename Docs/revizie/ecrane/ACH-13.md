# ACH-13 — Tipărire NIR (`/achizitii/receptii/:id/tipar`)

Fișiere FE: [ReceiptPrintPage.tsx](../../../src/Web/erp-web/src/purchasing/ReceiptPrintPage.tsx). BE: modulul Achiziții ([Erp.Purchasing.Application](../../../src/Modules/Purchasing/Erp.Purchasing.Application/)).

## Analiză

- Ecranul „Tipărire NIR”.
- BE: verificat accesul — citirile după Id filtrează pe firma din antet (`CompanyId = @CompanyId`), comenzile primesc firma din context (`ICurrentContext.CompanyId`), concurență prin `RowVersion`, mesajele de eroare în română.
- Niciun defect găsit la revizie (pagina de tipar, fără acțiuni pe server).

## Corecții și îmbunătățiri

- [x] Nicio corecție necesară pe ecran la revizie.

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate pentru acest ecran; contractul OpenAPI nu se schimbă.
