# ADM-02 — Utilizatori (`/admin/utilizatori`)

Fișiere FE: [UsersPage.tsx](../../../src/Web/erp-web/src/users/UsersPage.tsx), [UserForm.tsx](../../../src/Web/erp-web/src/users/UserForm.tsx), [UserTabs.tsx](../../../src/Web/erp-web/src/users/UserTabs.tsx), [userApi.ts](../../../src/Web/erp-web/src/users/userApi.ts), [LoadError.tsx](../../../src/Web/erp-web/src/components/LoadError.tsx) (nou, comun).
BE: [UserCommands.cs](../../../src/Modules/Core/Erp.Core.Application/Users/UserCommands.cs), [UserQueries.cs](../../../src/Modules/Core/Erp.Core.Application/Users/UserQueries.cs), [UserStore.cs](../../../src/Modules/Core/Erp.Core.Infrastructure/Users/UserStore.cs).
SQL: `core.usp_User_Save`, `core.usp_UserRoleAssignment_Save`, `core.usp_User_GetAccount`, `core.usp_User_EnsureManageable` (nou). Machetele 06, 06b, 06c (Nucleu).

## Analiză

- Lista cu indicatori, căutare, filtre și paginare; fișa cu tab-urile Cont, Roluri și firme, Preferințe (un singur formular), Securitate, Sesiuni, Istoric; parola temporară arătată o singură dată.
- FE: validare zod aliniată cu serverul (nume de utilizator, extern complet, durata maximă a accesului extern), erorile serverului pe câmpuri, garda modificărilor nesalvate, propriile roluri nu se trimit.
- BE: validator complet, separarea drepturilor (nu-și schimbă singur rolurile și nu se dezactivează), contul de autentificare (ids) în aceeași tranzacție, outbox `UtilizatorDezactivat`, audit fără date personale.
- SQL: ultimul administrator al instalării protejat (50015), ADMIN singurul rol pe instalare (50034), atribuirile normalizate pe nod, limita de utilizatori din licență.
- **Securitate:** `Core.User.Manage` se verifica doar pe firma curentă, iar comenzile nu țineau cont de aria administratorului. Un administrator de utilizatori al unei singure firme putea:
  - să creeze un cont cu rolul ADMIN pe toată instalarea și, cu parola temporară primită, să se autentifice ca administrator al instalării;
  - să reseteze parola sau 2FA-ul administratorului instalării sau al utilizatorilor altor firme, preluându-le contul;
  - să atribuie roluri pe firme pe care nu le administrează.

## Corecții și îmbunătățiri

- [x] **Securitate** SQL: `core.usp_User_EnsureManageable` (eroarea 50038 → `CORE_USER_OUT_OF_SCOPE`, 403). Administratorul instalării (ADMIN pe instalare) administrează pe oricine. Ceilalți administrează doar utilizatori fără rol pe instalare și cu toate rolurile pe firme pe care au `Core.User.Manage`, și atribuie roluri doar pe acele firme (cu punctele de lucru și locațiile lor) sau pe grupuri pe care au ei înșiși `Core.User.Manage`; niciodată pe instalare.
- [x] **Securitate** BE: verificarea se aplică la salvare (cont nou: rolurile cerute; cont existent: utilizatorul și rolurile noi), resetarea parolei, deblocare, resetarea 2FA și închiderea sesiunilor; propriul cont rămâne pe regulile existente de separare a drepturilor.
- [x] **Decizie (Aurelian, 03.12.2026): administratorii de firmă sau de grup văd doar partea lor.** Lista și indicatorii (`usp_User_Search`), fișa, istoricul și sesiunile arată doar utilizatorii din aria administratorului (`core.fn_UserManageableUsers`: fără rol pe instalare, cu toate rolurile pe firmele lui; cei fără niciun rol incluși, ca să le poată atribui roluri); propriul cont, oricând. Listele fișei (`usp_UserLookups_Get`) au doar firmele, grupurile, punctele de lucru și locațiile din aria lui; „Toată instalarea” apare doar administratorului instalării (`CanAssignInstallation`). Aria e definită o singură dată, în `core.fn_UserManageArea`.
- [x] BE: refuzul de arie se traduce în 403 și pe interogări (`UserStore.EnsureManageableAsync`), nu doar pe comenzi.
- [x] FE: rolurile se trimit doar dacă s-au schimbat (`rolesChanged`); înainte, salvarea oricărei alte modificări rescria rolurile peste cele schimbate între timp de alt administrator.
- [x] FE: limitele de lungime ale serverului și în browser: prenume și nume 100, motivul accesului 500 (`validation.maxLength`).
- [x] FE: erorile de încărcare (ecran, listă, fișă) au „Reîncearcă”; componenta comună `LoadError`, folosită și în ADM-01.
- [x] Teste: SQL/BE — administratorul unei firme nu acordă roluri pe altă firmă sau pe instalare, nu resetează parola / 2FA administratorului instalării, administrează colegii firmei lui, iar un coleg cu rol și pe altă firmă iese din aria lui; FE — `rolesChanged`, `addMonths`.

## Rămase (decizie sau alt ecran)

- [x] **Securitate, CFG — Roluri:** `SaveUserPermissionOverrides` și `SaveRole` (`Core.Role.Manage`) aveau aceeași problemă de arie (excepții pe toate firmele, roluri ale instalării modificate de un manager de roluri al unei firme). Tratat la tab-ul Roluri, în revizia [CFG-09](CFG-09.md) (`CompanyScope.EnsureInstallation`, testul `Roles_and_all_company_overrides_are_managed_only_at_installation_level`); bifat aici la 16.12.2026.

## Verificare

- SQL + BE (`ERP_TEST_SQL_SERVER=Valeria`): `UserIntegrationTests` + `CoreApiTests` — 34 de teste trec, inclusiv cel nou (`Company_user_administrator_manages_only_users_and_roles_of_its_companies`: acțiuni, listă, fișă, istoric, liste ale fișei); toată suita `Erp.Core.Tests` — 211 teste trec.
- FE: toată suita — 76 de fișiere, 291 de teste trec; `tsc -b` și `eslint` fără erori.
- `dotnet build Erp.slnx`: fără erori de compilare (copierea în `Erp.Host` / `Erp.Worker` a fost blocată de procesele pornite, nu de cod).
- Contractul OpenAPI regenerat (`npm run api`, după repornirea backend-ului): doar `UserLookupsDto.canAssignInstallation`.
