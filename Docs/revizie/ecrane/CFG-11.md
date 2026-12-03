# CFG-11 — Dimensiuni (`/admin/config/dimensiuni`)

Fișiere FE: [DimensionsTab.tsx](../../../src/Web/erp-web/src/dimensions/DimensionsTab.tsx), [DimensionSettings.tsx](../../../src/Web/erp-web/src/dimensions/DimensionSettings.tsx), [DefaultDimensions.tsx](../../../src/Web/erp-web/src/dimensions/DefaultDimensions.tsx), [dimensionsApi.ts](../../../src/Web/erp-web/src/dimensions/dimensionsApi.ts).
BE: [Dimensions.cs](../../../src/Modules/Core/Erp.Core.Application/Dimensions/Dimensions.cs), [DimensionRules.cs](../../../src/Modules/Core/Erp.Core.Application/Dimensions/DimensionRules.cs).
SQL: `core.usp_Dimension_List`, `core.usp_DimensionValue_Save`, `core.usp_DimensionType_Save`, `core.usp_DimensionCombination_*`, `core.usp_DefaultDimension_*`. Macheta 07k; 02.01, 3.5–3.6.

## Analiză

- Valorile dimensiunilor pe firmă (ierarhie, responsabil, valabilitate), tipurile (livrate și ale clientului), combinațiile blocate pe firma din antet și dimensiunile implicite pe partener / articol / locație.
- BE: validatoare complete, mesaje în română; combinațiile și implicitele cer firma din antet (`CORE_COMPANY_REQUIRED`); partenerul / articolul trebuie să fie vizibile (proprietar, 3.4); audit.
- SQL: valoarea nouă intră doar într-o firmă pe care utilizatorul are `Core.Dimension.Manage` (`fn_UserCompanies`); firma și tipul nu se schimbă după creare; părintele din aceeași firmă și tip, fără cicluri; codul unic pe firmă și tip cu `UPDLOCK, HOLDLOCK`; o valoare cu copii activi nu se dezactivează; tipurile livrate nu se dezactivează, un tip cu valori active nici atât; combinațiile ordonate (TypeA < TypeB), fără duplicat; concurență prin `RowVersion`.
- Tipurile de dimensiuni sunt la nivelul instalării și se administrează cu `Core.Dimension.Manage` (aceeași decizie ca la tipurile de adrese, CFG-03): specificația (3.6 punctul 15) le pune în ecranul Dimensiuni.
- **Defecte FE:** erorile de încărcare (lista, combinațiile, dimensiunile implicite) apăreau fără „Reîncearcă”; formularul tipului de dimensiune nu avea gardă pentru modificări nesalvate.

## Corecții și îmbunătățiri

- [x] FE: `LoadError` cu „Reîncearcă” pe lista valorilor, pe combinațiile blocate și pe dimensiunile implicite (folosite și în fișele partenerului, articolului și locației).
- [x] FE: garda modificărilor nesalvate pe formularul tipului de dimensiune (marcat curat după salvare).

## Verificare

- FE: `tsc -b` și `eslint` fără erori; suita `dimensions` trece.
- BE / SQL nemodificate; contractul OpenAPI nu se schimbă.
