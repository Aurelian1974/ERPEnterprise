# CFG-01 — Serii (`/admin/config/serii`)

Fișiere FE: [SeriesTab.tsx](../../../src/Web/erp-web/src/config/SeriesTab.tsx), [SeriesRules.tsx](../../../src/Web/erp-web/src/config/SeriesRules.tsx), [orgApi.ts](../../../src/Web/erp-web/src/org/orgApi.ts).
BE: [NumberSeriesRequests.cs](../../../src/Modules/Core/Erp.Core.Application/NumberSeries/NumberSeriesRequests.cs), [NumberSeriesRules.cs](../../../src/Modules/Core/Erp.Core.Application/NumberSeries/NumberSeriesRules.cs), [OrganizationStore.cs](../../../src/Modules/Core/Erp.Core.Infrastructure/Organization/OrganizationStore.cs), [NumberSeriesRuleStore.cs](../../../src/Modules/Core/Erp.Core.Infrastructure/Organization/NumberSeriesRuleStore.cs).
SQL: `core.usp_NumberSeries_List`, `core.usp_NumberSeries_Save`, `core.usp_NumberSeries_Close`, `core.usp_NumberSeriesRule_List`, `core.usp_NumberSeriesRule_Save`. Macheta 07c (Nucleu).

## Analiză

- Seriile firmei (filtre an / doar fiscale) cu fișa în dreapta; sub ele, regulile de alegere a seriei (02.01, 3.6 punctul 16). Firma vine din `?firma=` (legătura din fișa firmei, ADM-01) sau din firma curentă.
- BE: `Core.NumberSeries.Manage` pe firma din antet, `CompanyScope` pe firma din cale; validatoare complete; audit la salvare și închidere.
- SQL: seria fiscală folosită nu-și mai schimbă tipul, punctul de lucru, prefixul, anul sau numărul următor (50024); unicitatea prefixului cu `UPDLOCK, HOLDLOCK`; o singură serie implicită deschisă (index filtrat); închiderea cu `RowVersion`. Toate procedurile filtrează pe `CompanyId`; indecșii `UX_NumberSeries_Key` și `IX_NumberSeriesRule_Company` încep cu `CompanyId`.
- **Defect:** din legătura fișei firmei (`?firma=` cu altă firmă decât cea curentă), seriile se încărcau pe firma cerută, dar regulile se cereau fără antetul `X-Company-Id` → 403 („Operațiunea privește altă firmă…”) la listă și la salvare.
- Regula accepta orice utilizator (și unul fără acces la firmă sau inactiv), deși lista îi oferea doar pe cei ai firmei.

## Corecții și îmbunătățiri

- [x] FE: regulile (listă, creare, modificare) pe firma afișată (`forCompany`), ca seriile.
- [x] FE: erorile de încărcare (serii, reguli, liste) folosesc `LoadError` cu „Reîncearcă”; o eroare la serii nu mai apare ca „Nu există serii”.
- [x] FE: garda modificărilor nesalvate pe fișa seriei (`isDirty`) și pe regulă doar când s-a schimbat ceva (înainte era activă la simpla deschidere).
- [x] FE: utilizatorul unei reguli care nu mai e în listă (inactiv / fără acces) rămâne vizibil în câmp, nu apare ca „oricare” păstrându-se ascuns la salvare.
- [x] FE: mesajul prefixului invalid din resurse (`series.prefixInvalid`).
- [x] SQL: `usp_NumberSeriesRule_Save` cere ca utilizatorul condiției să fie activ și să aibă un rol pe firmă (`core.fn_AssignmentScope`; 50021 → `CORE_INVALID_REFERENCE`).
- [x] BE: prefixul regulii se salvează cu majuscule, ca prefixul seriei.
- [x] Teste: `Series_comes_from_the_user_choice_then_the_matching_rule_then_the_default` — utilizatorul fără acces la firmă respins, prefixul salvat cu majuscule.

## Verificare

- SQL + BE (`ERP_TEST_SQL_SERVER=Valeria`): `OrganizationIntegrationTests` + `CoreApiTests` — 25 trec; toată suita `Erp.Core.Tests` — 214 din 215 trec. Picătura (`Last_active_installation_administrator_cannot_be_deactivated_or_lose_the_role`: `CORE_USER_OUT_OF_SCOPE` în loc de `CORE_LAST_ADMINISTRATOR`) apare identic și fără aceste modificări; nu ține de serii.
- FE: toată suita — 294 de teste trec; `tsc -b` și `eslint` fără erori.
- Contractul OpenAPI nu se schimbă.
