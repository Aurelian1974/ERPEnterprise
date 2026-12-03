# FIN-03 — Document de casă (`/finante/trezorerie/casa/document`)

Fișiere FE: [CashDocumentPage.tsx](../../../src/Web/erp-web/src/finance/CashDocumentPage.tsx). BE: modulul Finanțe ([Erp.Finance.Application](../../../src/Modules/Finance/Erp.Finance.Application/)).

## Analiză

- Ecranul „Document de casă”.
- BE: verificat accesul — citirile după Id filtrează pe firma din antet (`CompanyId = @CompanyId`), comenzile primesc firma din context (`ICurrentContext.CompanyId`), concurență prin `RowVersion`, mesajele de eroare în română.
- Niciun defect găsit la revizie.

## Corecții și îmbunătățiri

- [x] Nicio corecție necesară pe ecran la revizie.

## Rămas (nemodificat)

- Formularul folosește `isSubmitting` din react-hook-form pentru blocarea butoanelor; nu s-a adăugat `useExclusive` (ar dubla mecanismul).

## Verificare

- FE: toată suita, `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate pentru acest ecran; contractul OpenAPI nu se schimbă.
