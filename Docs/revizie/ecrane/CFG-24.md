# CFG-24 — Stocuri · Clienți (`/admin/config/stocuri-clienti`)

Fișiere FE: [StockConfigTabs.tsx](../../../src/Web/erp-web/src/inventory/StockConfigTabs.tsx), [stockConfigApi.ts](../../../src/Web/erp-web/src/inventory/stockConfigApi.ts).
SQL comun: `inv.usp_StockSettings_Get`, `inv.usp_StockSettings_Save` (rândul setărilor firmei, concurență prin `RowVersion`, 54014). 02.05, S1–S7.

## Analiză

- Durata minimă rămasă cerută de client (pe model sau grupă) și regulile de rezervare pe client (durată, prioritate), pe firma din antet (`inv.usp_PartnerShelfLifeRule_Save`, `inv.usp_PartnerReservationRule_Save`: `MERGE` cu `HOLDLOCK`, fără valoare = ștergere).
- **Defect FE:** o eroare la încărcarea regulilor lăsa tabelele goale, fără mesaj.

## Corecții și îmbunătățiri

- [x] FE (comun tuturor filelor Stocuri): eroarea de încărcare a setărilor cu `LoadError` și „Reîncearcă”; garda modificărilor nesalvate pe formularul setărilor (marcat curat după salvare); „Salvează” dezactivat cât rulează salvarea; erorile de salvare cu `problemMessage` (mesajele câmpurilor, nu doar titlul).
- [x] FE: eroarea de încărcare a regulilor clienților cu `LoadError` și „Reîncearcă”.

## Rămas

- Procedurile regulilor pe client verifică doar existența partenerului, nu și vizibilitatea lui pentru utilizator (proprietarul, 3.4); alegerea vine din selectorul de parteneri, care arată doar partenerii vizibili. De reluat la revizia modulului Stocuri, dacă proprietarii se aplică strict și aici.

## Verificare

- FE: `tsc -b`, `eslint` și suita `inventory` trec.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
