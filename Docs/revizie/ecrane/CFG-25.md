# CFG-25 — Stocuri · Inventar (`/admin/config/stocuri-inventar`)

Fișiere FE: [StockConfigTabs.tsx](../../../src/Web/erp-web/src/inventory/StockConfigTabs.tsx), [stockConfigApi.ts](../../../src/Web/erp-web/src/inventory/stockConfigApi.ts).
SQL comun: `inv.usp_StockSettings_Get`, `inv.usp_StockSettings_Save` (rândul setărilor firmei, concurență prin `RowVersion`, 54014). 02.05, S1–S7.

## Analiză

- Numărarea oarbă, pragurile de renumărare (procent, valoare), pragul de aprobare, înghețarea stocului la inventar — din rândul comun (`@HasExtras = 1`).

## Corecții și îmbunătățiri

- [x] FE (comun tuturor filelor Stocuri): eroarea de încărcare a setărilor cu `LoadError` și „Reîncearcă”; garda modificărilor nesalvate pe formularul setărilor (marcat curat după salvare); „Salvează” dezactivat cât rulează salvarea; erorile de salvare cu `problemMessage` (mesajele câmpurilor, nu doar titlul).

## Verificare

- FE: `tsc -b`, `eslint` și suita `inventory` trec.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
