# CFG-23 — Stocuri · Loturi și serii (`/admin/config/stocuri-loturi`)

Fișiere FE: [StockConfigTabs.tsx](../../../src/Web/erp-web/src/inventory/StockConfigTabs.tsx), [stockConfigApi.ts](../../../src/Web/erp-web/src/inventory/stockConfigApi.ts).
SQL comun: `inv.usp_StockSettings_Get`, `inv.usp_StockSettings_Save` (rândul setărilor firmei, concurență prin `RowVersion`, 54014). 02.05, S1–S7.

## Analiză

- Regula de alegere la expirare, zilele de avertizare, verificarea loturilor neidentificate; regulile identificatorilor seriali pe model sau grupă (`inv.usp_ItemSerialIdentifierRule_Save`: tipul trebuie să existe, fie model, fie grupă — 54471 / 54018; `MERGE` cu `HOLDLOCK`).
- **Defect FE:** o eroare la încărcarea regulilor lăsa tabelul gol, fără mesaj.

## Corecții și îmbunătățiri

- [x] FE (comun tuturor filelor Stocuri): eroarea de încărcare a setărilor cu `LoadError` și „Reîncearcă”; garda modificărilor nesalvate pe formularul setărilor (marcat curat după salvare); „Salvează” dezactivat cât rulează salvarea; erorile de salvare cu `problemMessage` (mesajele câmpurilor, nu doar titlul).
- [x] FE: eroarea de încărcare a regulilor identificatorilor cu `LoadError` și „Reîncearcă”.

## Verificare

- FE: `tsc -b`, `eslint` și suita `inventory` trec.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
