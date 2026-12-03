# CFG-27 — Achiziții · Generale (`/admin/config/achizitii-generale`)

Fișiere FE: [PurchaseSettingsTab.tsx](../../../src/Web/erp-web/src/purchasing/PurchaseSettingsTab.tsx).
BE: [PurchaseSettings.cs](../../../src/Modules/Purchasing/Erp.Purchasing.Application/Settings/PurchaseSettings.cs). SQL: `purch.usp_PurchaseSettings_Get`, `_Ensure`, `_Save`. 02.04, A1 3.7; macheta a1-06.

## Analiză

- Setările de achiziții ale firmei: fluxul recepției, toleranțele, comenzile (confirmare, reaprobare, trimitere), facturile și e-Factura primite, importul (cursuri, comisionar vamal), gestiunea implicită a recepției. Citire pentru toți autentificații, salvare cu `Purch.Settings.Manage`.
- BE: validator complet (procente 0–100, praguri nenegative, valori din listă); auditul păstrează valoarea veche și pe cea nouă; rândul firmei se creează o singură dată (`_Ensure`, sigur la deschideri simultane).
- SQL: aceleași limite refuzate și în procedură (53008), concurență prin `RowVersion` (53014); comisionarul vamal are cheie străină spre `core.Partner`.
- **Defect:** gestiunea implicită a recepției nu are cheie străină (gestiunile sunt ale Stocurilor) și nu era verificată: se putea salva Id-ul unei gestiuni a altei firme, inactive sau inexistente, propus apoi pe NIR-uri.
- FE: garda modificărilor nesalvate și „Salvează” blocat în timpul salvării existau; eroarea de încărcare apărea ca text, fără „Reîncearcă”.

## Corecții și îmbunătățiri

- [x] BE: gestiunea implicită a recepției se verifică prin `IWarehouseLookup` (contractul Stocurilor): a firmei curente și activă, altfel `PURCH_SETTINGS_WAREHOUSE_INVALID`.
- [x] FE: eroarea de încărcare cu `LoadError` și „Reîncearcă”; eroarea de salvare cu `problemMessage` comun.
- [x] Teste: SQL — în `Settings_are_saved_with_optimistic_concurrency_limits_and_permission`, gestiunea altei firme și cea inactivă sunt refuzate, gestiunea proprie se salvează.

## Verificare

- SQL + BE (`ERP_TEST_SQL_SERVER=Valeria`): `PurchasingConfigurationIntegrationTests` și `ServiceConfirmationIntegrationTests` — 12 teste trec.
- FE: `tsc -b`, `eslint` și suita `purchasing` (71 de teste) trec.
- Contractul OpenAPI nu se schimbă.
