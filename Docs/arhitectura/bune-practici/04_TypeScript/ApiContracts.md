# Bune practici · TypeScript: contractul API (`UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: clientul API din `src/Web/erp-web/src/api` și orice tip care descrie o cerere sau un răspuns.
- Versiune țintă: TypeScript 5.9, tipuri generate din OpenAPI
- Reguli legate: [datele de pe server](../03_React/State_DataFetching.md) (`UI-03a`), sumele ca text (`NET-25`, `UI-05`, în [bani și rotunjiri](../05_ERP_Domain/Money_Rounding.md)), rutele și numele operațiilor (`NET-26`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „10” = [Interfață și temă vizuală](../../10-interfata-tema/INTERFATA_TEMA.md). Regulile au fost mutate pe 15.12.2026 din `FRONTEND_REACT.md`, cu textul neschimbat în „Detalii”; confruntarea cu sursele: [raportul bibliografiei React](../RAPORT-BIBLIOGRAFIE-REACT.md).

## UI-03b — Tipurile API se generează din contractul OpenAPI, nu se scriu de mână
- Nivel: O
- Detalii: Tipurile API se generează din contractul OpenAPI (`src/api/schema.d.ts`), nu se scriu de mână; după o schimbare de contract se regenerează.
- Motiv: Un tip scris de mână rămâne în urmă față de server fără ca compilatorul să observe.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Corect: Tipuri luate din `src/api/schema.d.ts`
- Greșit: O interfață `InvoiceDto` scrisă de mână lângă componentă
- Verificare: automată în mediul end-to-end: `npm run check:api`, rulat de `build/test-e2e.ps1` înaintea testelor, regenerează contractul de la Host și îl compară cu `openapi/erp-api.json` și `src/api/schema.d.ts`; la diferență testele nu mai pornesc. Nu rulează în `eod.ps1` și nici la commit, deci la revizuire se verifică manual: după o schimbare de contract, `npm run api` (cu Host pornit) și ambele fișiere în același commit. Limita revizuirii cunoscută ([proba T10](../RAPORT-PROBA-REVIZUIRE.md), secțiunea 4): un `schema.d.ts` completat de mână după forma generatorului nu se deosebește în diff de unul generat; îl prinde `npm test` (`tests/check-api.test.ts`, rulat și pe GitHub) când nu se potrivește cu `openapi/erp-api.json`, iar un `openapi/erp-api.json` rămas în urma Host-ului, numai `check:api` în mediul end-to-end
