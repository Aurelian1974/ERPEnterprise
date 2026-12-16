# GEN-02 — Autentificare în doi pași (`/cont/2fa`)

Fișiere FE: [TwoFactorPage.tsx](../../../src/Web/erp-web/src/account/TwoFactorPage.tsx), [Field.tsx](../../../src/Web/erp-web/src/components/Field.tsx) (`TextField.autoComplete`).
BE: [TwoFactorApi.cs](../../../src/Auth/Erp.Auth/Web/TwoFactorApi.cs) (`/api/account/two-factor`), [AccountText.resx](../../../src/Auth/Erp.Auth/AccountText.resx).
SQL: ➖ — fără proceduri proprii; datele sunt în `ids.UserAccount` prin Identity (cheia TOTP criptată, codurile de rezervă).

## Analiză

- Starea (activă / inactivă / obligatorie); activarea cu cod QR, cheia manuală, parola contului și codul TOTP; codurile de rezervă afișate o singură dată, cu descărcare; dezactivarea cu parola și confirmare; 2FA obligatoriu nu se dezactivează.
- BE: endpoint-uri autorizate cu antiforgery (cookie), cheia TOTP stabilă între afișare și confirmare, `RefreshSignInAsync` după schimbare (amprenta de securitate se actualizează, celelalte sesiuni se revalidează).
- **Securitate:** parola se verifica cu `CheckPasswordAsync`, fără numărătoarea de încercări greșite: dintr-o sesiune lăsată deschisă sau furată, parola contului se putea ghici fără limită (blocarea după 5 încercări era doar pe pagina de autentificare).

## Corecții și îmbunătățiri

- [x] **Securitate** BE: parola de la activare / dezactivare trece prin `CheckPasswordSignInAsync(lockoutOnFailure: true)`: aceeași blocare ca la autentificare. La blocare: toate sesiunile contului se revocă (și cea furată), încercarea intră în `core.LoginEvent`, administratorii sunt anunțați (`UtilizatorBlocat`, outbox), răspunsul e 401 `IDS_ACCOUNT_LOCKED`, iar aplicația trimite la autentificare.
- [x] FE: eroarea de încărcare a stării arăta „Nu s-a salvat”; acum `LoadError` cu „Reîncearcă”.
- [x] FE: validarea codului ca pe server (6 cifre, spațiile și cratimele ignorate; înainte trecea și „------”), mesaj în `ro.ts` (`twoFactor.codeFormat`), nu text fix în cod.
- [x] FE: `autocomplete` pe câmpuri (`current-password`, `one-time-code`) — managerii de parole și telefoanele completează corect; `TextField` primește `autoComplete`.
- [x] FE: descărcarea codurilor de rezervă revocă legătura după o secundă (revocarea imediată poate anula descărcarea în unele browsere).
- [x] Teste: Auth — `Wrong_passwords_on_the_2fa_screen_lock_the_account_and_close_the_session`; FE — `TwoFactorPage.test.tsx` (eroare de încărcare cu „Reîncearcă”).

- [x] **Decizie (Aurelian, 03.12.2026): 2FA obligatoriu pentru toți utilizatorii** (înainte doar externi și Administrator). `UserRules.TwoFactorRequired`: toți, cu excepția accesului extern tehnic și a conturilor de sistem fără rolul Administrator. Migrarea `2026.12.123_User_TwoFactorRequiredForAll` îl cere conturilor existente la următoarea autentificare; administratorii nu sunt atinși (administratorul instalării îl are deja, cel al bazei de dezvoltare cu parola din user-secrets rămâne fără, prin `Erp.DevDatabase`). Textele din fișa și lista de utilizatori actualizate.

## Rămase (decizie sau alt ecran)

- [x] Regenerarea codurilor de rezervă fără dezactivarea 2FA (pasul G13, 16.12.2026): formularul „Coduri de rezervă noi” din ecran, cu parola contului și un cod din aplicație (`POST /api/account/two-factor/recovery-codes`); codurile vechi își pierd valabilitatea. Cerința ambelor confirmări e o decizie a sesiunii autonome, de revăzut de Aurelian. Codul din aplicație greșit numără încercări ca parola greșită, la activare și la codurile noi (pasul G14).

## Verificare

- Auth (`ERP_TEST_SQL_SERVER=Valeria`): `Erp.Auth.Tests` — 34 de teste trec, inclusiv cel nou.
- FE: toată suita — 77 de fișiere, 292 de teste trec; `tsc -b` și `eslint` fără erori.
- Contractul OpenAPI nu se schimbă (doar un cod de eroare nou).
