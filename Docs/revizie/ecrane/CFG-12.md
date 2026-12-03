# CFG-12 — Precizie (`/admin/config/precizie`)

Fișiere FE: [PrecisionTab.tsx](../../../src/Web/erp-web/src/precision/PrecisionTab.tsx), [precisionApi.ts](../../../src/Web/erp-web/src/precision/precisionApi.ts).
BE: [Precision.cs](../../../src/Modules/Core/Erp.Core.Application/Precision/Precision.cs). SQL: `core.usp_PrecisionPolicy_List`, `core.usp_PrecisionPolicy_Save`, `core.usp_Precision_Resolve`. Macheta 07d; 02.01, 3.5.

## Analiză

- Politicile de zecimale (preț și cantitate 0–6, valoarea fixă 2 — cerință fiscală), modul de rotunjire, firmele care folosesc politica și previzualizarea pe un exemplu. Date la nivelul instalării, dreptul `Core.Precision.Manage`.
- BE: validator complet, mesaje în română; audit.
- SQL: cod unic fără diferență de majuscule cu `UPDLOCK, HOLDLOCK` (50018); politica implicită a unei firme nu se dezactivează (50010); valoarea rămâne 2 și la modificare; concurență prin `RowVersion`. Schimbarea afectează doar documentele noi (documentele își memorează valorile).
- FE: garda modificărilor nesalvate exista. **Defect:** eroarea de încărcare apărea ca text, fără „Reîncearcă”.

## Corecții și îmbunătățiri

- [x] FE: eroarea de încărcare cu `LoadError` și „Reîncearcă”.

## Verificare

- FE: `tsc -b` și `eslint` fără erori.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
