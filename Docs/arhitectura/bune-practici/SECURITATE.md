# Bune practici · Securitate și GDPR în cod (`SEC-`)

Parte din [Bune practici](BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo. Se citește la intrări de la utilizator, importuri, fișiere încărcate, date personale, secrete și dependențe. Securitatea bazei de date (login, criptare pe coloană, audit imuabil) e în [securitatea bazei](01_SQLServer/Security.md), `SP-19`–`SP-21`; secretele din configurare în [backend](BACKEND_NET.md), `NET-17`, `NET-18`.

| ID | Nivel | Regulă |
| --- | --- | --- |
| `SEC-01` | O | Orice intrare de la utilizator sau din fișiere importate e tratată ca nesigură: validată (`NET-11`), parametrizată în SQL (`SP-06`, `NET-07`), codificată la afișare (React o face implicit; fără `dangerouslySetInnerHTML`). |
| `SEC-02` | O | Secretele (parole SQL, certificatul ANAF, cheile de criptare, licența Syncfusion) nu apar niciodată în cod, în Git, în jurnale sau în mesaje de eroare. |
| `SEC-03` | O | Datele personale se citesc doar cu permisiunea dedicată, iar accesul se jurnalizează (de exemplu `Core.Partner.ViewPersonalData`). Exporturile de date personale sunt acțiuni auditate. |
| `SEC-04` | O | Dependențele (NuGet, npm, acțiunile GitHub) se țin la zi: Dependabot deschide PR-urile (săptămânal pentru pachete, `GIT-04`), iar ele se unesc cel târziu lunar; pachetele ținute pe loc (MediatR 12.x, Hangfire) sunt cele numite în `GIT-04`. O vulnerabilitate critică cunoscută blochează livrarea: `build/check-vulnerabilities.ps1` o caută la fiecare livrare, iar `ci-web.yml` la fiecare schimbare de UI. |
| `SEC-05` | O | Fișierele încărcate (atașamente, importuri) au limită de dimensiune, listă de tipuri permise și nu se execută niciodată; numele de fișier se generează de sistem. |
| `SEC-06` | O | Scrierile autentificate cu cookie cer token antiforgery, iar API-ul răspunde 401/403 fără redirect; conturile tehnice și POS folosesc chei API, tratate ca secrete (`SEC-02`). Detaliile: [Instalare și actualizare](../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md), secțiunea 8. |
| `SEC-07` | O | Firma curentă și utilizatorul vin din sesiune (`ICurrentContext`), niciodată dintr-un câmp al cererii; o înregistrare a altei firme se comportă ca inexistentă (404), iar filtrarea se face și în SQL (`SP-25`). Permisiunea se verifică pe server pentru fiecare comandă (`NET-04`), oricare ar fi starea butoanelor din interfață (`UI-07`). |
