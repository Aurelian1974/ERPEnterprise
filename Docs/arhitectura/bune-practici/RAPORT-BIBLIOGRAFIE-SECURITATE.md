# Bune practici · Raportul bibliografiei de securitate (R74)

Parte din [planul restructurării](PLAN-STANDARDE.md), secțiunea 7, 25.12.2026. Confruntă regulile `SEC-01`–`SEC-07` din [Securitate și GDPR](02_CSharp/Security.md) cu sursele din [SURSE.md](SURSE.md) și cu codul. Nu e o parte cu reguli. **Stare: închis**, în afara punctelor din secțiunea 4, care așteaptă o decizie. Aurelian a aprobat pe 25.12.2026 repararea abaterilor din cod, completarea surselor și cele două precizări.

## 1. Ce s-a citit

| Sursă | Cât |
| --- | --- |
| `OWASP-INPUT`, `OWASP-UPLOAD` | Integral, fără exemplele de cod |
| `OWASP-IDOR` | Integral până la exemplul Java |
| `OWASP-DEPS` | Integral, fără exemplele de cod |
| `OWASP-XXE` | „Introduction”, „General Guidance” și partea de .NET până la „XmlReader” |
| `OWASP-XSS` | „Framework Security”, „XSS Defense Philosophy” |
| `OWASP-SECRETS` | Secțiunile 1, 2.1–2.4 și 8.1–8.3 |
| `OWASP-LOGGING` | „Data to exclude”, „Verification” |
| `OWASP-CSRF` | „Introduction”, „Built-In Or Existing CSRF Implementations”, „Synchronizer Token Pattern” (începutul) |
| `OWASP-AUTHZ` | „Deny by Default”, „Validate the Permissions on Every Request”, „Ensure Lookup IDs…”, „Exit Safely…”, „Implement Appropriate Logging”, „Create Unit and Integration Test Cases…” |
| `MS-ANTIFORGERY` | „Require antiforgery validation”, „Automatically validate…”, „Override…”, „JavaScript, AJAX, and SPAs” (începutul), „Antiforgery with API controllers” (începutul) |
| `GDPR` | Art. 5 și art. 32, în română |

## 2. Confirmări (câmpul „Sursă” completat)

| Regulă | Sursă | Ce spune sursa |
| --- | --- | --- |
| `SEC-01` | `OWASP-INPUT`, `OWASP-XSS`, `OWASP-XXE` | Validarea nu înlocuiește parametrizarea și codificarea la afișare; datele partenerilor se validează la trecerea graniței de încredere; `dangerouslySetInnerHTML` e o portiță a cadrului; DTD-ul se dezactivează ori de câte ori se poate |
| `SEC-02` | `OWASP-SECRETS`, `OWASP-LOGGING` | Secretele scrise în cod și în configurări sunt problema de pornire; un secret nu se scrie niciodată în jurnal; parolele, tokenurile, șirurile de conexiune și cheile se exclud din jurnale |
| `SEC-03` | `GDPR` art. 5 alin. (1) lit. (f) și alin. (2), art. 32 alin. (1), (2) și (4) | Protecție împotriva accesului neautorizat; operatorul trebuie să poată demonstra respectarea. Permisiunea dedicată și jurnalul de acces sunt mijlocul ales de noi: regulamentul nu le numește |
| `SEC-04` | `OWASP-DEPS` | Analiză automată a dependențelor de la începutul proiectului; tratarea fiecărei vulnerabilități sau acceptarea scrisă a riscului. Pragul „critică” și unirea lunară rămân decizie proprie |
| `SEC-05` | `OWASP-UPLOAD` | Listă de extensii permise, nume generat de aplicație, limită de mărime; la fișierele dezarhivate, limita se socotește după dezarhivare |
| `SEC-06` | `OWASP-CSRF`, `MS-ANTIFORGERY` | Se folosește protecția din cadru; cererile care schimbă starea cer token, dacă autentificarea e cu cookie. Răspunsul 401/403 fără redirect rămâne decizie proprie |
| `SEC-07` | `OWASP-IDOR`, `OWASP-AUTHZ` | Utilizatorul se ia din sesiune, căutarea se face numai în datele la care are acces, iar permisiunea se verifică pe server la fiecare cerere. Răspunsul 404 pentru înregistrarea altei firme rămâne decizie proprie |

## 3. Precizări în reguli și abateri reparate

| Regulă | Precizare | Codul |
| --- | --- | --- |
| `SEC-01` | XML-ul din afară se citește cu DTD-ul refuzat | .NET nu încarcă entitățile externe și limitează expansiunea, dar `XDocument` accepta DTD. Refuzat din R228 (`ExternalXml`) |
| `SEC-05` | Limita se aplică și conținutului dezarhivat | Măsurat: un ZIP de 298 KB se desface în 300 MB. Limitat din R228 (`ArchiveLimits`); tot atunci au primit limită planul alternativ și nomenclatorul INS |
| `SEC-01`, `SEC-03` | Fără schimbare de text | Reparate în R228: formulele din CSV-ul marjei și exportul partenerilor fără audit |

## 4. Ce recomandă sursele și nu avem

- Detectarea automată a secretelor înainte de commit (`OWASP-SECRETS`, 8.1): R229 din [Rămase generale](../RAMASE-GENERALE.md).
- Permisiune dedicată pentru exportul partenerilor, care conține telefon, e-mail și adresă: azi ajunge `Core.Partner.View` (`SEC-03`, prima parte): R229.
- Antetele HTTP `nosniff` și CSP nu vin din sursele citite aici, ci din verificarea codului: tot R229.
- Antivirus sau reconstrucția fișierului și păstrarea pe alt server (`OWASP-UPLOAD`): neadoptate; sursa le cere „dacă sunt disponibile”, iar aplicația e on-premise, cu utilizatori autentificați.
