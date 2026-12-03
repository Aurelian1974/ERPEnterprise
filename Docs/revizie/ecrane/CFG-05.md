# CFG-05 — Setări (`/admin/config/setari`)

Fișiere FE: [SettingsTab.tsx](../../../src/Web/erp-web/src/config/SettingsTab.tsx), [problem.ts](../../../src/Web/erp-web/src/api/problem.ts).
BE: [Smtp.cs](../../../src/Modules/Core/Erp.Core.Application/Settings/Smtp.cs), setările instalării (`GetInstallationSettings` / `SaveInstallationSettings`).
SQL: setările instalării (`core.Setting`, prin `ISettingsStore`). Macheta 07f.

## Analiză

- Două carduri: adresa serviciului web ANAF (TVA) și emailul SMTP al instalării; drept `Core.Settings.Manage`, audit fără parolă; parola SMTP criptată cu Data Protection, niciodată întoarsă (`hasPassword`).
- ANAF: validare https în browser și pe server, „Folosește adresa implicită”, gardă de modificări nesalvate — corect.
- SMTP:
  - erorile de validare apăreau doar ca titlu generic („Datele trimise nu sunt valide”), fără mesajul câmpului;
  - fără gardă de modificări nesalvate, fără „Renunță”, butoanele se puteau apăsa de mai multe ori;
  - „Trimite email de test” folosește setările **salvate** — cu modificări nesalvate, testul verifica altceva decât ce vede utilizatorul;
  - **Securitate:** se accepta autentificare (utilizator + parolă) fără criptare — credențialele circulau în clar;
  - mesajele validatorului pentru port și lungimi erau cele implicite, în engleză.

## Corecții și îmbunătățiri

- [x] **Securitate** BE: cu criptarea „fără”, utilizatorul SMTP trebuie să fie gol (autentificarea cere STARTTLS sau SSL/TLS).
- [x] BE: mesaje în română pentru port, criptare și lungimile câmpurilor.
- [x] FE: `problemMessage` comun (`api/problem.ts`) — erorile pe câmp ajung în banner; folosit și de regulile seriilor (CFG-01) în locul copiei locale.
- [x] FE SMTP: gardă de modificări nesalvate, „Renunță”, butoane blocate în timpul cererii; testul e dezactivat cât există modificări nesalvate, cu explicația „salvați întâi”.
- [x] FE: erorile de încărcare (ANAF, SMTP) cu `LoadError` și „Reîncearcă”; mesajul lungimii adresei ANAF în română.
- [x] Teste: `EmailIntegrationTests` — autentificarea fără criptare refuzată pe `userName`.

## Verificare

- Vezi verificarea grupului CFG (suitele `Erp.Core.Tests` și FE, `tsc -b`, `eslint`). Contractul OpenAPI nu se schimbă.
