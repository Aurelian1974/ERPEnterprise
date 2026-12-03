# GEN-01 — Acasă (`/`)

Fișiere: [HomePage.tsx](../../../src/Web/erp-web/src/home/HomePage.tsx), [HomePage.test.tsx](../../../src/Web/erp-web/src/home/HomePage.test.tsx), [AppShell.tsx](../../../src/Web/erp-web/src/shell/AppShell.tsx) (încărcarea sesiunii), [GetCurrentUser.cs](../../../src/Modules/Core/Erp.Core.Application/Me/GetCurrentUser.cs) (`GET /api/core/me`), procedurile `core.usp_User_GetPermissions`, `core.usp_User_GetCompanies`, `core.usp_User_GetNodes`. Macheta: [02-acasa.png](../../arhitectura/02-module-principale/01-nucleu/ecrane/02-acasa.png).

## Analiză

- Pagina folosește doar utilizatorul curent din `AppShell`; încărcarea și eroarea sesiunii sunt tratate în `AppShell` (mesaj + „Reîncearcă”).
- Față de machetă lipsesc: indicatorii, graficul vânzări/încasări, scadențarul, e-Factura, documentele recente, „Personalizează”, „Document nou”. Acestea depind de Vânzări, Integrări și de agregări care nu există încă (comentariul din cod le amână explicit). Rămân în afara reviziei.
- Se pot face acum, cu ecranele existente: **perioada deschisă** în subtitlu (Finanțe, `GET /api/finance/periods`) și cardul **Acțiuni rapide**.
- BE: handler-ul fără validator (query fără parametri), autorizare `[AuthenticatedUser]`, fără scriere (nu e nevoie de tranzacție/outbox); teste de API există (`CoreApiTests`, 3 cazuri pe `/api/core/me`).
- SQL: procedurile filtrează pe `@UserId` și `@CompanyId`; firma cerută fără rol este refuzată (devine 0); indecși existenți pe `core.UserRoleAssignment` (`UserId, CompanyId`, `CompanyGroupId`, `CompanyId`); fără valori zecimale.

## Corecții și îmbunătățiri

- [x] FE: subtitlu cu perioada deschisă (prima lună „Deschisă” a firmei curente), numai cu modulul Finanțe și `Fin.Period.View`; fără eroare vizibilă dacă cererea eșuează (informație secundară).
- [x] FE: card „Acțiuni rapide” (machetă): Notă contabilă (`Fin.ManualEntry.Create`), Extras bancar (`Fin.BankStatement.Import`), Preia facturi SPV (`Purch.Inbox.View`), Comandă de achiziție (`Purch.Order.Manage`), Balanță de verificare (`Fin.Report.TrialBalance`) — fiecare doar cu modulul licențiat și permisiunea; cardul lipsește dacă nu e niciuna. „Factură client” și „Plată furnizor” vin cu Vânzările, respectiv cu plata din Trezorerie.
- [x] FE: stare goală pentru lista de module (licență fără module).
- [x] FE: salut cu numele de utilizator când numele afișat e gol.
- [x] FE: avertismentul „Licența expiră în curând” cu `role="status"` (nu e urgent); expirarea rămâne `role="alert"`.
- [x] i18n: cheia nefolosită `home.today` eliminată; textele noi cu diacritice.
- [x] Teste FE: perioada deschisă, acțiunile rapide după permisiuni, stările goale.
- [x] BE: fără modificări necesare.
- [x] SQL: fără modificări necesare.

## Verificare

- `npx vitest run src/home`: 7 teste trec (salut, nume lipsă, licență în consultare și care expiră, module goale, acțiuni și perioadă, module fără licență).
- `npx vitest run` (toată suita FE): 74 de fișiere, 287 de teste trec. `npx tsc -b`: fără erori.
- BE și SQL: doar revizuite (neschimbate); testele `CoreApiTests` pe `/api/core/me` nu au fost rulate în această trecere.

## Rămas pentru module viitoare

Indicatorii, graficul, scadențarul clienților, e-Factura, documentele recente, „Personalizează”, „Document nou” (vezi Analiză).
