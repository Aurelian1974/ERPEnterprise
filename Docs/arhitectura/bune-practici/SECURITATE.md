# Bune practici · Securitate și GDPR în cod (`SEC-`)

Parte din [Bune practici](BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo. Se citește la intrări de la utilizator, importuri, fișiere încărcate, date personale, secrete și dependențe. Securitatea bazei de date (login, criptare pe coloană, audit imuabil) e în [proceduri SQL](SQL_PROCEDURI.md), `SP-19`–`SP-21`; secretele din configurare în [backend](BACKEND_NET.md), `NET-17`, `NET-18`.

| ID | Nivel | Regulă |
| --- | --- | --- |
| `SEC-01` | O | Orice intrare de la utilizator sau din fișiere importate e tratată ca nesigură: validată (`NET-11`), parametrizată în SQL (`SP-06`, `NET-07`), codificată la afișare (React o face implicit; fără `dangerouslySetInnerHTML`). |
| `SEC-02` | O | Secretele (parole SQL, certificatul ANAF, cheile de criptare, licența Syncfusion) nu apar niciodată în cod, în Git, în jurnale sau în mesaje de eroare. |
| `SEC-03` | O | Datele personale se citesc doar cu permisiunea dedicată, iar accesul se jurnalizează (de exemplu `Core.Partner.ViewPersonalData`). Exporturile de date personale sunt acțiuni auditate. |
| `SEC-04` | O | Dependențele (NuGet, npm, acțiunile GitHub) se țin la zi: Dependabot deschide PR-urile (săptămânal pentru pachete, `GIT-04`), iar ele se unesc cel târziu lunar; pachetele ținute pe loc (MediatR 12.x, Hangfire) sunt cele numite în `GIT-04`. O vulnerabilitate critică cunoscută blochează livrarea. |
| `SEC-05` | O | Fișierele încărcate (atașamente, importuri) au limită de dimensiune, listă de tipuri permise și nu se execută niciodată; numele de fișier se generează de sistem. |
