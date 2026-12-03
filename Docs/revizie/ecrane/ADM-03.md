# ADM-03 — Angajați (`/admin/angajati`)

Fișiere FE: [EmployeesPage.tsx](../../../src/Web/erp-web/src/employees/EmployeesPage.tsx), [employeeApi.ts](../../../src/Web/erp-web/src/employees/employeeApi.ts).
BE: [Employees.cs](../../../src/Modules/Core/Erp.Core.Application/Employees/Employees.cs), [EmployeeStore.cs](../../../src/Modules/Core/Erp.Core.Infrastructure/Employees/EmployeeStore.cs), [SqlErrors.cs](../../../src/Modules/Core/Erp.Core.Infrastructure/Data/SqlErrors.cs).
SQL: `core.usp_Employee_Search`, `core.usp_Employee_Get`, `core.usp_EmployeeLookups_Get`, `core.usp_Employee_Save`. Macheta 06d (Nucleu).

## Analiză

- Lista cu căutare, filtre (firmă, fără cont, inactivi) și paginare; fișa în dreapta cu General și Istoric; legătura cu contul de utilizator.
- FE: validare zod (marcă, nume, email, telefon, date), erorile serverului pe câmpuri, garda modificărilor nesalvate.
- BE: validator complet, audit fără date personale; emailul contului de autentificare urmează fișa în aceeași tranzacție.
- SQL: marca unică pe firmă, punctul de lucru al firmei, contul legat actualizat.
- **Securitate:** `Core.Employee.View` / `Manage` se verificau doar pe firma curentă, dar procedurile nu filtrau pe firmă. Cine avea dreptul pe firma A:
  - vedea angajații tuturor firmelor (nume, email, telefon, date de angajare);
  - crea sau muta angajați pe orice firmă;
  - schimba emailul de serviciu al unui angajat cu cont — copiat în contul de autentificare — și, prin „Am uitat parola”, prelua contul (inclusiv al unui administrator).

## Corecții și îmbunătățiri

- [x] **Securitate** SQL: lista, indicatorul „activi”, fișa și listele fișei (firme, puncte de lucru) doar pe firmele cu `Core.Employee.View` ale utilizatorului (`core.fn_UserCompanies`); un angajat al altei firme apare ca inexistent (404, fără să i se dezvăluie existența). Istoricul verifică întâi fișa.
- [x] **Securitate** SQL: salvarea cere `Core.Employee.Manage` pe firma nouă și pe cea veche (50039 → `CORE_COMPANY_OUT_OF_SCOPE`, 403).
- [x] **Securitate** SQL: schimbarea emailului unui angajat cu cont cere ca utilizatorul legat să fie în aria de administrare a celui care salvează (`core.fn_UserManageableUsers`, ADM-02) sau să fie chiar el (50038 → `CORE_USER_OUT_OF_SCOPE`).
- [x] SQL: verificarea mărcii unice cu `UPDLOCK, HOLDLOCK` (două salvări simultane nu mai ajung la eroarea brută de index).
- [x] FE: erorile de încărcare (ecran, listă, fișă) folosesc `LoadError` cu „Reîncearcă”.
- [x] FE: departament și funcție — cel mult 100 de caractere și în browser, ca pe server.
- [x] Teste: SQL/BE — `Employee_manager_of_one_company_sees_and_saves_only_employees_of_that_company` (listă, fișă, istoric, liste, creare / mutare pe altă firmă, emailul contului din afara ariei).

## Verificare

- SQL + BE (`ERP_TEST_SQL_SERVER=Valeria`): `UserIntegrationTests` + `CoreApiTests` trec, inclusiv testul nou; toată suita `Erp.Core.Tests` — 212 teste trec.
- FE: toată suita — 291 de teste trec; `tsc -b` și `eslint` fără erori.
- Contractul OpenAPI nu se schimbă (semnăturile endpoint-urilor sunt aceleași).
- Indecși: `UX_Employee_CompanyId_EmployeeNoKey` începe cu `CompanyId`; nu e nevoie de index nou.
