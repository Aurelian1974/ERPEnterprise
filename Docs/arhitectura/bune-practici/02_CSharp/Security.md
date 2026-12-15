# Bune practici · Securitate și GDPR în cod (`SEC-, NET-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: intrări de la utilizator, importuri, fișiere încărcate, date personale, secrete, configurare și dependențe, în backend și în interfață.
- Versiune țintă: .NET 10
- Reguli legate: [securitatea bazei de date](../01_SQLServer/Security.md) (`SP-19`–`SP-21`), izolarea pe firmă în SQL (`SP-25`), jurnalele (`NET-18`), permisiunile (`NET-04`, `UI-07`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md) (pipeline-ul comenzilor: flux 4.1; criteriile A1–A22: secțiunea 12); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `SECURITATE.md` și `BACKEND_NET.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie se adaugă la a doua parte a pasului T5 din [plan](../PLAN-STANDARDE.md).

## SEC-01 — Orice intrare de la utilizator sau din fișiere importate e tratată ca nesigură
- Nivel: O
- Detalii: Orice intrare de la utilizator sau din fișiere importate e tratată ca nesigură: validată (`NET-11`), parametrizată în SQL (`SP-06`, `NET-07`), codificată la afișare (React o face implicit; fără `dangerouslySetInnerHTML`).
- Motiv: Injecția SQL și scripturile strecurate în pagină pornesc de la o intrare luată drept sigură.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Greșit: `dangerouslySetInnerHTML` cu text venit de la utilizator; valori concatenate în SQL
- Verificare: manual la revizuire

## SEC-02 — Secretele nu apar niciodată în cod, în Git, în jurnale sau în mesaje de eroare
- Nivel: O
- Detalii: Secretele (parole SQL, certificatul ANAF, cheile de criptare, licența Syncfusion) nu apar niciodată în cod, în Git, în jurnale sau în mesaje de eroare.
- Motiv: Un secret ajuns în Git sau într-un jurnal trebuie socotit compromis.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Verificare: manual la revizuire

## SEC-03 — Datele personale se citesc doar cu permisiunea dedicată, iar accesul se jurnalizează
- Nivel: O
- Detalii: Datele personale se citesc doar cu permisiunea dedicată, iar accesul se jurnalizează (de exemplu `Core.Partner.ViewPersonalData`). Exporturile de date personale sunt acțiuni auditate.
- Motiv: Trebuie să se poată arăta cine a văzut datele personale ale cuiva și cu ce drept.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## SEC-04 — Dependențele se țin la zi, iar o vulnerabilitate critică cunoscută blochează livrarea
- Nivel: O
- Detalii: Dependențele (NuGet, npm, acțiunile GitHub) se țin la zi: Dependabot deschide PR-urile (săptămânal pentru pachete, `GIT-04`), iar ele se unesc cel târziu lunar; pachetele ținute pe loc (MediatR 12.x, Hangfire) sunt cele numite în `GIT-04`. O vulnerabilitate critică cunoscută blochează livrarea: `build/check-vulnerabilities.ps1` o caută la fiecare livrare, iar `ci-web.yml` la fiecare schimbare de UI.
- Motiv: O vulnerabilitate cunoscută dintr-un pachet e calea de atac cea mai la îndemână.
- Sursă: DECIZIE-PROPRIE: revizuirea din 15.12.2026, validată de Aurelian
- Verificare: `build/check-vulnerabilities.ps1` din `build/eod.ps1`; `npm audit` în `ci-web.yml`; Dependabot

## SEC-05 — Fișierele încărcate au limită de dimensiune, listă de tipuri permise și nu se execută niciodată
- Nivel: O
- Detalii: Fișierele încărcate (atașamente, importuri) au limită de dimensiune, listă de tipuri permise și nu se execută niciodată; numele de fișier se generează de sistem.
- Motiv: Un fișier încărcat e conținut străin ajuns pe server.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## SEC-06 — Scrierile autentificate cu cookie cer token antiforgery, iar API-ul răspunde 401/403 fără redirect
- Nivel: O
- Detalii: Scrierile autentificate cu cookie cer token antiforgery, iar API-ul răspunde 401/403 fără redirect; conturile tehnice și POS folosesc chei API, tratate ca secrete (`SEC-02`). Detaliile: [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md), secțiunea 8.
- Motiv: Fără antiforgery, o pagină străină poate trimite scrieri cu cookie-ul utilizatorului.
- Sursă: DECIZIE-PROPRIE: regulile din 08, secțiunea 8, trecute în Bune practici pe 15.12.2026 (DR5)
- Verificare: manual la revizuire

## SEC-07 — Firma curentă și utilizatorul vin din sesiune, niciodată dintr-un câmp al cererii
- Nivel: O
- Detalii: Firma curentă și utilizatorul vin din sesiune (`ICurrentContext`), niciodată dintr-un câmp al cererii; o înregistrare a altei firme se comportă ca inexistentă (404), iar filtrarea se face și în SQL (`SP-25`). Permisiunea se verifică pe server pentru fiecare comandă (`NET-04`), oricare ar fi starea butoanelor din interfață (`UI-07`).
- Motiv: Un câmp din cerere poate fi schimbat de client, deci ar da acces la datele altei firme.
- Sursă: DECIZIE-PROPRIE: invarianta din `AGENTS.md`, regulă validată de Aurelian pe 15.12.2026 (DR5)
- Corect: `context.CompanyId` din `ICurrentContext`
- Greșit: `request.CompanyId` folosit la filtrare
- Verificare: manual la revizuire

## NET-17 — Configurarea prin Options, validată la pornire; fără secrete în `appsettings.json`
- Nivel: O
- Detalii: Configurarea prin Options pattern, validată la pornire (`ValidateOnStart`). Fără secrete în `appsettings.json`: parolele și cheile stau criptate cu ASP.NET Core Data Protection, cu inelul de chei în bază, protejat cu certificatul instalării și cu cheie de recuperare (08, secțiunea 5.12).
- Motiv: O configurare greșită trebuie să oprească pornirea, nu să apară la prima folosire, iar un secret din fișier ajunge în copii și în Git.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## NET-23 — Fără identificatori literali în cod pentru utilizator, firmă, rol sau alte înregistrări
- Nivel: O
- Detalii: Fără identificatori literali în cod pentru utilizator, firmă, rol sau alte înregistrări (`UserId = 1`, `?? 1`). Utilizatorul vine din `ICurrentContext`; în consumatori și joburi, contextul e al sistemului (`SystemEventContext`). Utilizatorul sistem are o singură constantă cu nume, în Nucleu, folosită numai unde nu există context; fără constante duplicate prin module. Un eveniment care produce modificări în numele cuiva poartă utilizatorul care l-a declanșat (de exemplu `MergedBy` pe `PartenerUnificat`), consumatorul îl folosește pentru audit, iar un test verifică faptul că evenimentul publicat îl conține. Revenirea la utilizatorul contextului e permisă numai pentru mesajele vechi, fără câmp (`NET-24`).
- Motiv: Un `1` scris în cod ascunde cine a făcut operația și se potrivește numai pe baza pe care a fost scris.
- Sursă: DECIZIE-PROPRIE: revizuirea din 15.12.2026, validată de Aurelian
- Corect: `context.UserId` din `ICurrentContext`; `MergedBy` purtat de eveniment
- Greșit: `MergedBy > 0 ? MergedBy : 1`, `UserId = 1`
- Verificare: manual la revizuire
