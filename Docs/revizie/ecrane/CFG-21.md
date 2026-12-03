# CFG-21 — Stocuri · Generale (`/admin/config/stocuri-generale`)

Fișiere FE: [StockConfigTabs.tsx](../../../src/Web/erp-web/src/inventory/StockConfigTabs.tsx), [stockConfigApi.ts](../../../src/Web/erp-web/src/inventory/stockConfigApi.ts).
SQL comun: `inv.usp_StockSettings_Get`, `inv.usp_StockSettings_Save` (rândul setărilor firmei, concurență prin `RowVersion`, 54014). 02.05, S1–S7.

## Analiză

- Metoda de evaluare implicită, politica de stoc negativ, predarea gestiunii, zilele de retrodatare, transferurile, recalcularea costului, repartizarea cheltuielilor de achiziție; metoda de descărcare la amănunt (separat, `inv.usp_RetailDischargeMethod_Set`: se schimbă doar de la începutul lunii, fără mișcări în luna curentă — 54315).
- Nivelul de evidență se schimbă din ecranul depozitelor (verificare stoc zero); aici doar se afișează.
- Setările sunt pe firma din antet; salvarea trimite tot rândul cu versiunea lui.

## Corecții și îmbunătățiri

- [x] FE (comun tuturor filelor Stocuri): eroarea de încărcare a setărilor cu `LoadError` și „Reîncearcă”; garda modificărilor nesalvate pe formularul setărilor (marcat curat după salvare); „Salvează” dezactivat cât rulează salvarea; erorile de salvare cu `problemMessage` (mesajele câmpurilor, nu doar titlul).

## Verificare

- FE: `tsc -b`, `eslint` și suita `inventory` trec.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
