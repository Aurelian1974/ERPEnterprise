# CFG-19 — Solduri inițiale (`/admin/config/finante-solduri-initiale`)

Fișiere FE: [OpeningBalancesTab.tsx](../../../src/Web/erp-web/src/finance/OpeningBalancesTab.tsx).
SQL: `fin.usp_OpeningBalanceImport_Save`, `_Validate`, `_Get`, `_Cancel`, `fin.usp_OpeningBalance_Import`; lucrarea de import prin `IImportJobs` (Nucleu).

## Analiză

- Încărcarea balanței de pornire (sold inițial, rulaje, sold final) pe firma curentă, validarea pe rânduri, generarea notelor de deschidere și rulaj, anularea înainte de alte înregistrări în lună.
- SQL: toate procedurile filtrează pe firma curentă; un singur import activ pe firmă; validarea contului (analitic, al planului firmei), a partenerului cerut și a egalității sold inițial + rulaje = sold final; anularea refuzată dacă luna are alte note.
- Lucrarea de import (stare, progres, erori) folosește magazia comună a Nucleului: după revizia CFG-07 (`usp_ImportJob_Get` / `_List` pe firmă) lucrarea unei firme nu se mai vede și nu se mai acționează din alta — se aplică și aici.
- **Defect FE:** eroarea de încărcare a lucrării apărea ca text, fără „Reîncearcă”.

## Corecții și îmbunătățiri

- [x] FE: eroarea de încărcare cu `LoadError` și „Reîncearcă”.
- [x] (din CFG-07) lucrările de import vizibile doar firmei lor.

## Verificare

- FE: `tsc -b` și `eslint` fără erori.
- SQL + BE: suita `Erp.Finance.Tests` rulată la sfârșitul grupului CFG (schimbarea din `ImportJobStore`).
