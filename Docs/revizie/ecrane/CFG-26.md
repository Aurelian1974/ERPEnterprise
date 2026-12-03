# CFG-26 — Stocuri · Rapoarte și declarații (`/admin/config/stocuri-rapoarte`)

Fișiere FE: [StockConfigTabs.tsx](../../../src/Web/erp-web/src/inventory/StockConfigTabs.tsx), [stockConfigApi.ts](../../../src/Web/erp-web/src/inventory/stockConfigApi.ts).
SQL comun: `inv.usp_StockSettings_Get`, `inv.usp_StockSettings_Save` (rândul setărilor firmei, concurență prin `RowVersion`, 54014). 02.05, S1–S7.

## Analiză

- Zilele fără mișcare, ora concordanței și intervalele de vechime cu procentul de depreciere (`inv.usp_AgingBucket_Save`: primul de la 0, cel mult 10, procente 0–100 — 54809; lista înlocuiește intervalele firmei).
- **Defect FE:** o eroare la încărcarea intervalelor lăsa tabelul gol, fără mesaj.

## Corecții și îmbunătățiri

- [x] FE (comun tuturor filelor Stocuri): eroarea de încărcare a setărilor cu `LoadError` și „Reîncearcă”; garda modificărilor nesalvate pe formularul setărilor (marcat curat după salvare); „Salvează” dezactivat cât rulează salvarea; erorile de salvare cu `problemMessage` (mesajele câmpurilor, nu doar titlul).
- [x] FE: eroarea de încărcare a intervalelor de vechime cu `LoadError` și „Reîncearcă”.

## Verificare

- FE: `tsc -b`, `eslint` și suita `inventory` trec.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
