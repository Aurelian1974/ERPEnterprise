# CFG-09 — Roluri (`/admin/config/roluri`)

Fișiere FE: [RolesTab.tsx](../../../src/Web/erp-web/src/roles/RolesTab.tsx), [roleApi.ts](../../../src/Web/erp-web/src/roles/roleApi.ts).
BE: [Roles.cs](../../../src/Modules/Core/Erp.Core.Application/Users/Roles.cs), [OrganizationModel.cs](../../../src/Modules/Core/Erp.Core.Application/Organization/OrganizationModel.cs) (`CompanyScope`).
SQL: `core.usp_RoleMatrix_Get`, `core.usp_Role_Save`, `core.usp_Role_Delete`, `core.usp_UserPermissionOverride_Save`. Macheta 07e; 02.01, 8 și 11.

## Analiză

- Două vederi: „Pe rol” (drepturile unui rol) și „Roluri și utilizatori” (pe o firmă sau pe toate, cu excepțiile fiecărui utilizator); drept `Core.Role.Manage`; rolurile de sistem protejate; nimeni nu-și schimbă propriile excepții; administratorul nu primește excepții.
- **Securitate (escaladare):** rolurile sunt comune tuturor firmelor, dar `Core.Role.Manage` se verifica pe firma curentă. Cine avea dreptul doar pe firma A putea:
  - modifica orice rol — inclusiv pe cele pe care le are el pe alte firme — și astfel își extindea drepturile peste tot;
  - acorda excepții oricui pe **toate firmele** (`CompanyId` null) sau pe o altă firmă;
  - vedea matricea (utilizatorii și drepturile lor) oricărei firme.
- FE: o eroare de încărcare apărea ca „Se încarcă” plus banner.
- Test instabil, existent: `Last_active_installation_administrator_cannot_be_deactivated_or_lose_the_role` depindea de câți administratori lăsau celelalte teste; după ADM-02, refuzul vine din aria administratorului (`CORE_USER_OUT_OF_SCOPE`) înaintea regulii „ultimul administrator”.

## Corecții și îmbunătățiri

- [x] **Securitate** BE: crearea, modificarea, ștergerea rolurilor, vederea pe toate firmele și excepțiile pe toate firmele cer nivelul instalării (`CompanyScope.EnsureInstallation`, mesaj dedicat); excepțiile și matricea unei firme cer firma curentă (`CompanyScope.Ensure`). Regula e trecută în [Nucleu](../../arhitectura/02-module-principale/01-nucleu/NUCLEU.md) (secțiunea 8).
- [x] FE: cererile trimit `X-Company-Id: 0` pentru roluri și „toate firmele”, firma aleasă pentru o firmă; eroarea de încărcare cu `LoadError` și mesajul serverului.
- [x] Teste: `Roles_and_all_company_overrides_are_managed_only_at_installation_level`; testele de roluri și excepții rulează la nivelul instalării (`Install`); testul „ultimul administrator” verifică acum, determinist, refuzul din aria administratorului.

## Verificare

- SQL + BE (`ERP_TEST_SQL_SERVER=Valeria`): toată suita `Erp.Core.Tests` — 221 de teste trec.
- FE: `tsc -b`, `eslint`, testele `roles` și `config` trec.
- Contractul OpenAPI nu se schimbă (aceleași endpoint-uri; se schimbă antetul trimis).
