# CFG-22 — Stocuri · Documente (`/admin/config/stocuri-documente`)

Fișiere FE: [StockConfigTabs.tsx](../../../src/Web/erp-web/src/inventory/StockConfigTabs.tsx), [stockConfigApi.ts](../../../src/Web/erp-web/src/inventory/stockConfigApi.ts).
SQL comun: `inv.usp_StockSettings_Get`, `inv.usp_StockSettings_Save` (rândul setărilor firmei, concurență prin `RowVersion`, 54014). 02.05, S1–S7.

## Analiză

- Motivele de mișcare (doar citire, cu ajutor) și setările documentelor de stoc din rândul comun.
- **Defect FE:** eroarea de încărcare a motivelor apărea fără „Reîncearcă”.

## Corecții și îmbunătățiri

- [x] FE (comun tuturor filelor Stocuri): eroarea de încărcare a setărilor cu `LoadError` și „Reîncearcă”; garda modificărilor nesalvate pe formularul setărilor (marcat curat după salvare); „Salvează” dezactivat cât rulează salvarea; erorile de salvare cu `problemMessage` (mesajele câmpurilor, nu doar titlul).
- [x] FE: eroarea de încărcare a motivelor cu `LoadError` și „Reîncearcă”.

## Verificare

- FE: `tsc -b`, `eslint` și suita `inventory` trec.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
