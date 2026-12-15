# ADM-01 — Firme și structură (`/admin/firme`)

Fișiere FE: [OrgPage.tsx](../../../src/Web/erp-web/src/org/OrgPage.tsx), [OrgForms.tsx](../../../src/Web/erp-web/src/org/OrgForms.tsx), [CompanyTabs.tsx](../../../src/Web/erp-web/src/org/CompanyTabs.tsx), [orgApi.ts](../../../src/Web/erp-web/src/org/orgApi.ts), [CompanyUsersTab.tsx](../../../src/Web/erp-web/src/roles/CompanyUsersTab.tsx), [roleApi.ts](../../../src/Web/erp-web/src/roles/roleApi.ts).
BE: [OrganizationCommands.cs](../../../src/Modules/Core/Erp.Core.Application/Organization/OrganizationCommands.cs), [CompanyVersions.cs](../../../src/Modules/Core/Erp.Core.Application/Organization/CompanyVersions.cs), [Roles.cs](../../../src/Modules/Core/Erp.Core.Application/Users/Roles.cs) (`GetCompanyAccess`).
SQL: `core.usp_OrgTree_Get`, `core.usp_Company_Save`, `core.usp_CompanyGroup_Save`, `core.usp_Branch_Save`, `core.usp_Location_Save`. Macheta 03 (Nucleu).

## Analiză

- Arborele (grupuri, firme, puncte de lucru, locații) cu căutare și filtre; fișa nodului în dreapta; fișa firmei are tab-uri (General, Date pe perioade, Adrese, Contacte, Bănci, Serii, Utilizatori, Istoric).
- FE: validare zod pe toate formularele, erorile serverului mapate pe câmpuri, garda modificărilor nesalvate, citire doar pentru citire fără `Core.Company.Manage`; textele sunt în `ro.ts`.
- BE: validatoare FluentValidation pe toate comenzile, `[RequiresPermission]`, audit, `CompanyScope.Ensure` pe firma din cerere; `SaveCompany` scrie în outbox `FirmaModificata` în tranzacția comenzii.
- SQL: proceduri în tranzacția comenzii (`XACT_ABORT`), unicitate cu `UPDLOCK, HOLDLOCK`, `RowVersion`, filtrare pe `CompanyId`, verificări de ciclu în grupuri; capital social `decimal(19,2)`.
- Probleme găsite: vezi lista (marcate **eroare** sau **securitate**).

## Corecții și îmbunătățiri

- [x] **Eroare** FE: tab-urile „Date pe perioade” și „Istoric” nu trimit firma (`X-Company-Id`): pentru o firmă alta decât cea curentă serverul refuză („Operațiunea privește altă firmă…”).
- [x] **Securitate** BE: `GetCompanyAccess` (tab-ul Utilizatori) nu verifică firma cerută (`CompanyScope.Ensure`): cu `Core.User.Manage` pe firma A se citea accesul firmei B. FE: cererea trimite firma.
- [x] **Eroare** FE: fișa firmei nu se reinițializează la schimbarea firmei (tab-ul ales, data „se aplică de la”, panourile vizitate rămâneau de la firma anterioară): cheie pe firmă.
- [x] FE: după salvarea firmei se reîncarcă și „Date pe perioade” și „Istoric” (rămâneau vechi).
- [x] FE: data „se aplică de la” egală cu azi se trimite goală, ca ziua s-o decidă serverul (de la 16.12.2026 ziua României, în `core.usp_Company_Save` și în jobul `CompanyVersionJob`; la data reviziei era ziua UTC); altfel, după miezul nopții ora României, o modificare de azi ieșea „programată”.
- [x] FE: eroarea de încărcare a ecranului și a fișei firmei are buton „Reîncearcă” (înainte doar mesaj).
- [x] FE: capitalul social din „Date pe perioade” formatat din șir (`formatAmount`), fără conversie la `number`.
- [x] BE: validatoarele firmei, punctului de lucru și locației cer județul pentru România pe câmp (înainte doar eroarea generică din SQL „Țara sau județul nu există în nomenclator”); `CompanyId` trebuie > 0 la punct de lucru, locație, cont bancar, adresă și contact.
- [x] SQL: `usp_Company_Save` — firma-mamă a unui grup poate fi mutată într-un subgrup al grupului, cum spune regula (înainte doar în același grup).
- [x] Teste: BE (acces pe altă firmă refuzat, județ obligatoriu), SQL (firma-mamă în subgrup), FE (tab-urile trimit firma).

## Verificare

- SQL + BE (`ERP_TEST_SQL_SERVER=Valeria`): `OrganizationIntegrationTests` + `CoreApiTests` — 22 de teste trec, inclusiv cele 3 noi (acces pe altă firmă refuzat, județ obligatoriu pe câmp, firma-mamă mutată în subgrup / scoasă din grup refuzat); toată suita `Erp.Core.Tests` — 210 teste trec.
- FE: `CompanyTabs.test.tsx` nou (firma trimisă la „Date pe perioade” și „Istoric”, capital formatat din șir); toată suita — 75 de fișiere, 289 de teste trec; `tsc -b` și `eslint` fără erori.
- Contractul OpenAPI nu se schimbă (semnăturile endpoint-urilor sunt aceleași).
