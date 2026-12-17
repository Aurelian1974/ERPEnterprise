# AUTH-01…AUTH-06 — Autentificare (server de identitate, Razor)

Pagini: [Pages/Account](../../../src/Auth/Erp.Auth/Pages/Account/) (`/account/*`), texte în [AccountText.resx](../../../src/Auth/Erp.Auth/AccountText.resx), fluxul comun în [AccountFlow.cs](../../../src/Auth/Erp.Auth/Web/AccountFlow.cs). API-ul 2FA din „Contul meu” ([TwoFactorApi.cs](../../../src/Auth/Erp.Auth/Web/TwoFactorApi.cs)) folosește aceleași funcții.
SQL: `ids.usp_UserSession_Create` / `_Revoke` / `_Touch` (indexul filtrat pe sesiunile active), `core.usp_LoginEvent_Insert` (jurnalul și `UtilizatorBlocat` în outbox); fără probleme găsite.

## Analiză

- Cookie-uri `__Host-`, `Secure`, `HttpOnly`, `SameSite=Strict`; antiforgery pe toate formularele; `returnUrl` doar local și niciodată spre `/account`; mesajul de eroare nu spune dacă utilizatorul există; fiecare încercare în `core.LoginEvent`; pașii obligatorii (parolă, 2FA) au prioritate.
- **Securitate (AUTH-03, AUTH-04):** pagina `/account/2fa` verifica parola cu `CheckPasswordAsync`, iar `/account/password` cu `ChangePasswordAsync` — niciuna nu numără încercările greșite. Dintr-o sesiune lăsată deschisă sau furată, parola se putea ghici fără limită (aceeași problemă corectată pe API la GEN-02).
- AUTH-02: la blocare mesajul arăta durata configurată, nu minutele rămase (ca pe AUTH-01); un cod gol sau „------” consuma o încercare.
- Texte: „Reîncercați după 15 de minute” — greșit în română (sub 20 fără „de”).
- AUTH-03: cheia TOTP și codul QR erau generate de două ori (pagina și API-ul); descărcarea codurilor de rezervă revoca legătura imediat.

## Corecții și îmbunătățiri

- [x] **Securitate** AUTH-03 / AUTH-04: `AccountFlow.CheckPasswordAsync` — parola prin `CheckPasswordSignInAsync(lockoutOnFailure: true)`; la blocare se revocă toate sesiunile, încercarea intră în jurnal, administratorii sunt anunțați, utilizatorul iese și ajunge la `/account/login?Message=locked` cu mesajul explicativ. Folosită de pagina 2FA (activare și dezactivare), de pagina de parolă (parola curentă, mesaj „Parola curentă nu este corectă.”) și de API-ul 2FA.
- [x] AUTH-01 / AUTH-02: mesajul de blocare comun (`AccountFlow.LockedOutMessageAsync`) cu minutele rămase și pluralul corect („un minut”, „5 minute”, „20 de minute”).
- [x] AUTH-02 / AUTH-03 / API: codul TOTP trebuie să aibă exact 6 cifre înainte de verificare; un cod gol sau greșit ca formă nu consumă o încercare („Introduceți codul.”, „Codul din aplicație are 6 cifre.”).
- [x] AUTH-01: un utilizator deja autentificat care deschide `/account/login` merge la pasul obligatoriu sau în aplicație, nu revede formularul.
- [x] AUTH-03: cheia TOTP și codul QR într-un singur loc (`AccountFlow.AuthenticatorSetupAsync`); revocarea legăturii de descărcare după o secundă.
- [x] FE: textul de așteptare pe butoane (`data-busy`) la pasul 2FA, la activarea 2FA și la schimbarea parolei.
- [x] Specificația: [NUCLEU.md](../../arhitectura/02-module-principale/01-nucleu/NUCLEU.md) (rândurile „Parolă” și „Activare 2FA”).
- [x] Teste: `Wrong_current_passwords_on_the_password_page_lock_the_account_and_close_the_session`; în fluxul administratorului: `/account/login` autentificat trimite la `/`, codul 2FA greșit ca formă nu crește `AccessFailedCount`; unitare: pluralul minutelor, forma codului TOTP.

AUTH-05 (text static, trimite la administrator) și AUTH-06 (doar POST cu antiforgery, revocă sesiunea curentă, GET trimite la autentificare): fără corecții.

## Rămase (decizie sau funcționalitate nouă)

- [x] AUTH-05: recuperarea parolei prin email, cu link valabil 30 de minute spre `/account/reset` (pasul G48, 17.12.2026); fără server de email configurat, pagina cere în continuare administratorului resetarea.
- [ ] AUTH-01: „Autentificare cu contul Windows” (Active Directory) din specificație nu e implementată.
- [x] Regenerarea codurilor de rezervă fără dezactivarea 2FA (pasul G13, 16.12.2026; vezi [GEN-02](GEN-02.md)).

## Verificare

- `Erp.Auth.Tests` (`ERP_TEST_SQL_SERVER=Valeria`): 49 de teste trec, fără avertismente la compilare.
- Contractul OpenAPI nu se schimbă (API-ul 2FA păstrează rutele și codurile de eroare).
