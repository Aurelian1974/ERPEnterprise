# NOM-03 — Import nomenclatoare INS (`/configurare/nomenclatoare/import-ins`)

Fișiere FE: [ImportPages.tsx](../../../src/Web/erp-web/src/purchasing/ImportPages.tsx) (`NomenclatureImportPage`).
BE: [TradeNomenclatures.cs](../../../src/Modules/Core/Erp.Core.Application/Items/TradeNomenclatures.cs) (`AnalyzeNomenclatureImport`, `GetNomenclatureImport`, `DecideNomenclatureImport`, `ApplyNomenclatureImport`). 02.04 A6 3.7; macheta a6-08.

## Analiză

- Încărcarea fișierului INS (NC, termeni de livrare, natura tranzacției, moduri de transport), analiza cu propuneri (adăugat, schimbat, scos, cu înlocuitori și numărul de articole afectate), deciziile (pe grup sau pe linie) și aplicarea. Toate cu `Core.CnNomenclature.Manage`; audit.
- BE: anul 2000–2100, nomenclatoarele din listă, fișierul Base64 valid; aplicarea cere înlocuitor pentru codurile scoase folosite (`ReplacementRequired`) și actualizează codurile pe articole și variante.
- **Defecte FE:** aplicarea (ireversibilă din ecran, schimbă codurile articolelor) pornea fără confirmare; eroarea de încărcare a lotului nu se afișa.

## Corecții și îmbunătățiri

- [x] FE: confirmare înainte de „Aplică selecția” (`nomen.ins.applyConfirm`).
- [x] FE: eroarea de încărcare a lotului cu `LoadError` și „Reîncearcă”.

## Verificare

- FE: `tsc -b` și `eslint` fără erori; suita `purchasing` trece.
- BE nemodificat; contractul OpenAPI nu se schimbă.
