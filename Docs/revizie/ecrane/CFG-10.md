# CFG-10 — Cursuri valutare (`/admin/config/cursuri`)

Fișiere FE: [ExchangeRatesTab.tsx](../../../src/Web/erp-web/src/rates/ExchangeRatesTab.tsx), [ratesApi.ts](../../../src/Web/erp-web/src/rates/ratesApi.ts), [ratesModel.ts](../../../src/Web/erp-web/src/rates/ratesModel.ts).
BE: [ExchangeRates.cs](../../../src/Modules/Core/Erp.Core.Application/ExchangeRates/ExchangeRates.cs).
SQL: `core.usp_ExchangeRate_List`, `core.usp_ExchangeRate_Get`, `core.usp_ExchangeRate_SaveBatch`, `core.usp_ExchangeRate_SaveManual`, `core.usp_Currency_List`, `core.usp_Currency_SetActive`. Macheta 07b.

## Analiză

- Grila cursurilor BNR pe zile (ultimul curs cu data strict anterioară pentru documentele unei zile), preluarea manuală de la BNR, cursurile manuale (contracte cu curs fix, rapoarte interne) și activarea monedelor. Date la nivelul instalării.
- BE: drepturi separate (`ExchangeRateManageManual` pentru preluare și cursuri manuale, `NomenclatureManage` pentru monede); validator complet (curs pozitiv cu ≤ 6 zecimale, multiplicator 1/10/100/1000, motiv obligatoriu ≤ 500, `RowVersion` la modificare); audit.
- SQL: cursul BNR nu se modifică manual (50008); moneda activă, alta decât RON (50021); un singur curs manual pe monedă și zi cu `UPDLOCK, HOLDLOCK` (50018); concurență prin `RowVersion`. Leul nu se dezactivează; cursurile salvate rămân după dezactivarea monedei (documentele păstrează cursul propriu).
- Ziua „azi” este deja calculată pe ora României.
- **Defecte FE:** eroarea de încărcare apărea ca text, fără „Reîncearcă”; formularul cursului manual nu avea gardă pentru modificări nesalvate.

## Corecții și îmbunătățiri

- [x] FE: eroarea de încărcare cu `LoadError` și „Reîncearcă”.
- [x] FE: garda modificărilor nesalvate pe formularul cursului manual (marcat curat după salvare).

## Verificare

- FE: `tsc -b`, `eslint` și suita `rates` trec.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
