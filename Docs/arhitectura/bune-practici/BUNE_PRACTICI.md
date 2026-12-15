# ERP · Bune practici (SQL și cod)

14 noiembrie 2026 · Aurelian · **Validat**; starea fiecărei completări e în [Stare și istoric](#stare-și-istoric). · Versiune editabilă (anterioară împărțirii): https://claude.ai/artifact/JP7yeX8cA7AP8PRRMJGiTA

Acest document strânge regulile de scriere pentru tot codul ERP-ului: baza de date SQL Server, backend-ul .NET, frontend-ul React, testele și fluxul de lucru Git. E un document transversal: nu aparține unei secțiuni, ci se aplică tuturor. Pornește de la principiile P1–P10 din [01 Scop și principii](../01-scop-si-principii/SCOP_SI_PRINCIPII.md) și de la deciziile deja luate: Dapper și proceduri stocate fără ORM, SQL Server 2022, .NET 10, modular monolith, o bază de date per grup de client.

## Părțile documentului

Regulile sunt împărțite pe domenii, într-un fișier per parte. **Se citește doar partea atinsă de lucrare**, nu toate.

| Parte | Prefix | Conține | Se citește când lucrezi la |
| --- | --- | --- | --- |
| [SQL: schemă și date](SQL_SCHEMA.md) | `SQL-01`–`SQL-25` | Denumiri, tipuri de date, chei, indecși, collation case sensitive | Tabele, coloane, indecși, orice SQL cu denumiri sau text |
| [SQL: proceduri stocate](SQL_PROCEDURI.md) | `SP-01`–`SP-25` | Proceduri, tranzacții, concurență, securitatea bazei, șablonul de procedură, **plajele de coduri de eroare** | Proceduri, funcții, vederi, SQL din C#, `THROW` |
| [SQL: migrații DbUp](SQL_MIGRATII.md) | `MIG-01`–`MIG-07` | Locul și numele scripturilor, obiecte programabile, date livrate, compatibilitate | Scripturi din `Database/Migrations`, `Programmability`, `Seed` |
| [Backend .NET](BACKEND_NET.md) | `NET-01`–`NET-26` | Structura modulelor, MediatR, Dapper, erori, cod C#, exemplu complet | C#, proiecte .NET, contracte, endpoint-uri |
| [Frontend React](FRONTEND_REACT.md) | `UI-01`–`UI-18` | Structură, date, formulare, comportamentul ecranelor, temă vizuală | TypeScript, React, CSS, Razor |
| [Teste](TESTE.md) | `TST-01`–`TST-10` | Tipuri de teste, SQL real, collation în CI | Scrierea și rularea testelor |
| [Git și CI](GIT_CI.md) | `GIT-01`–`GIT-06` | Ramuri, mesaje de commit, revizuire, CI, versiuni, kit | Commit, pull request, workflow-uri, livrare |
| [Securitate și GDPR](SECURITATE.md) | `SEC-01`–`SEC-07` | Intrări nesigure, secrete, date personale, dependențe, fișiere încărcate | Importuri, încărcări, date personale, dependențe |
| [Checklist de revizuire](CHECKLIST_REVIZUIRE.md) | — | Verificările pentru o schimbare de cod și pentru un document de arhitectură | Revizuire (`GIT-03`), validarea unui document |

[Planul revizuirii din 15.12.2026](PLAN-REVIZUIRE.md) nu e o parte cu reguli: se citește numai când se lucrează la revizuire. La fel [planul restructurării standardelor](PLAN-STANDARDE.md) (trecerea la fișiere pe subiecte, bibliografia și revizuirea de către agent).

## Stare și istoric

| Dată | Ce s-a adăugat sau schimbat | Stare |
| --- | --- | --- |
| 14.11.2026 | Documentul inițial; regulile pentru baza case sensitive (`SQL-21`–`SQL-25`, `NET-21`, `TST-09`) | Validat de Aurelian, 14.11.2026 |
| 20.11.2026 | Tema vizuală (`UI-13`–`UI-17`), garda modificărilor nesalvate (`UI-18`), precizări la `MIG-02` și `MIG-04` despre versionarea automată a scripturilor | Validat de Aurelian, 20.11.2026 |
| 03.12.2026 | Împărțirea pe părți și [revizuirea din 03.12.2026](#revizuirea-din-03122026) (Claude) | Validat de Aurelian, 15.12.2026 |
| 15.12.2026 | [Revizuirea din 15.12.2026](#revizuirea-din-15122026) (Claude): `NET-22`–`NET-24`, `SP-22`–`SP-24`, `SQL-16`, `MIG-04` | Validat de Aurelian, 15.12.2026 |
| 15.12.2026 | [Revizuirea de formă și concordanță](#revizuirea-de-formă-și-concordanță-din-15122026) (Claude), după [plan](PLAN-REVIZUIRE.md) | Regulile noi și precizările (`SP-25`, `NET-25`, `NET-26`, `TST-10`, `SEC-04`, `SEC-06`, `SEC-07`) validate de Aurelian, 15.12.2026; lucrul rămas e în plan |

## Cum se aplică

**Fiecare regulă are un identificator** (de exemplu `SQL-07`, `NET-12`, `UI-03`, `TST-04`), ca documentele de arhitectură, revizuirile de cod și mesajele de commit să o poată referi scurt. Prefixul spune partea în care se găsește (tabelul de mai sus). În fiecare parte regulile sunt grupate pe teme, deci numerele nu sunt neapărat în ordine: o regulă se caută după identificator, nu după poziție.

**Două niveluri**, marcate în tabele cu **O** sau **R**:

- **Obligatoriu (O)**: se respectă întotdeauna. O abatere se acceptă doar scrisă, cu motiv, în documentul modulului (vezi mai jos).
- **Recomandat (R)**: implicit se respectă; se poate ignora când există un motiv bun, fără să fie nevoie de justificare scrisă.

**Cum ține cont de el fiecare document de arhitectură:**

1. Documentele detaliate (02.01–02.15 și secțiunile 03–10) nu repetă aceste reguli; le referă prin identificator acolo unde contează (de exemplu: „schema respectă `SQL-01`–`SQL-20`”).
2. Exemplele de cod și SQL din documente respectă regulile; un exemplu care nu le respectă e o greșeală de corectat.
3. Orice abatere apare în documentul modulului, în secțiunea 7 (Schema SQL) sau 6 (Contracte), într-un rând „Abatere de la `SQL-xx`: ce, de ce, până când” (sau „Permanentă”).
4. La validarea fiecărui document se verifică și conformitatea cu Bune practici ([checklist](CHECKLIST_REVIZUIRE.md#2-pentru-fiecare-document-de-arhitectură)).
5. Regulile se modifică doar prin revizuire; o regulă nouă primește următorul număr liber al prefixului, în partea lui, iar o regulă retrasă își păstrează numărul, marcat „retrasă”, ca referințele vechi să rămână corecte. O parte nouă se adaugă în tabelul de mai sus.

## Corespondența cu secțiunile vechi

Documentele scrise înainte de 03.12.2026 trimit la secțiunile documentului unic. Identificatorii regulilor nu s-au schimbat; secțiunile se găsesc astfel:

| Secțiune veche | Acum |
| --- | --- |
| 1 Cum se aplică | [Cum se aplică](#cum-se-aplică) (acest fișier) |
| 2.1–2.4 Schemă, tipuri, chei, collation | [SQL_SCHEMA.md](SQL_SCHEMA.md), secțiunile 1–4 |
| 3.1–3.3 Proceduri, tranzacții, securitate | [SQL_PROCEDURI.md](SQL_PROCEDURI.md), secțiunile 1–3 |
| 3.4 Migrații DbUp | [SQL_MIGRATII.md](SQL_MIGRATII.md) |
| 3.5 Șablon de procedură | [SQL_PROCEDURI.md](SQL_PROCEDURI.md#4-șablon-de-procedură), secțiunea 4 |
| 4.1–4.4 Backend .NET | [BACKEND_NET.md](BACKEND_NET.md), secțiunile 1–4 |
| 4.5 Exemplu de caz de utilizare | [BACKEND_NET.md](BACKEND_NET.md#5-exemplu-de-caz-de-utilizare-complet), secțiunea 5 |
| 5 Frontend | [FRONTEND_REACT.md](FRONTEND_REACT.md) |
| 6 Teste | [TESTE.md](TESTE.md) |
| 7.1 Git și revizuire | [GIT_CI.md](GIT_CI.md) |
| 7.2 Securitate și GDPR | [SECURITATE.md](SECURITATE.md) |
| 8.1–8.2 Checklist | [CHECKLIST_REVIZUIRE.md](CHECKLIST_REVIZUIRE.md) |
| 8.3 Plaje de coduri de eroare | [SQL_PROCEDURI.md](SQL_PROCEDURI.md#5-plaje-de-coduri-de-eroare-sql-per-modul), secțiunea 5 |

## Revizuirea de formă și concordanță din 15.12.2026

Făcută de Claude după [plan](PLAN-REVIZUIRE.md), la cererea lui Aurelian. Regulile noi și precizările de conținut au fost validate de Aurelian pe 15.12.2026; celelalte rânduri îndreaptă numai forma sau o trimitere rămasă în urmă.

| Regulă | Schimbare | Motiv |
| --- | --- | --- |
| Index | Tabelul [Stare și istoric](#stare-și-istoric) în locul paragrafului din antet; nota despre ordinea identificatorilor | Starea validărilor nu se putea citi |
| `MIG-07`, `TST-09` | „În CI” devine „la integrarea SQL (`GIT-04`)”; `MIG-07` numește testul de actualizare | Din 09.12.2026 verificările backend rulează local, din `build/eod.ps1` |
| `GIT-04`, `TST-03`, `TST-08` | Regula în câteva fraze; procedura de rulare mutată în secțiuni proprii (`GIT_CI.md` 2, `TESTE.md` 2 și 3), deciziile în `GIT_CI.md` 3. Niciun fapt scos, în afară de „scanare de dependențe vulnerabile” din lista verificărilor, care nu rulează (pasul R9 din plan) | Regulile erau celule de 400–1000 de cuvinte, cu „CI la fiecare push” contrazis de verificările locale din 09.12.2026 |
| `SP-25`, `SEC-07` | Izolarea pe firmă: `@CompanyId` din context în orice procedură pe tabele pe firmă; o înregistrare a altei firme e 404 | Invarianta din `AGENTS.md` nu avea regulă cu identificator; 1.280 din 1.611 proceduri aveau deja `@CompanyId`; celelalte 157 pe tabele pe firmă au fost verificate în pasul R12 din plan |
| `NET-25` | Sumele ca text zecimal în contractele API, serializare strictă | `UI-05` o cerea numai în interfață; practica e în `CoreApiRegistration`. Contractul avea circa 800 de câmpuri de sume ca număr JSON: au trecut la text prin `DecimalText`, regulă generală pentru tipurile `Erp.*` (decizia DR8, pasul R13 din plan, încheiat la 15.12.2026) |
| `NET-26` (R) | Convențiile rutelor și ale numelor de operații | Practica din `.Api` nu era scrisă |
| `UI-12` | Precizarea despre DropDownList | Era numai în `frontend.instructions.md`, fără regulă-sursă |
| `TST-10` (R) | Teste Vitest pentru interfață și Pester pentru scripturile de build | Rulează deja (`ci-web.yml`, `eod.ps1`), dar nicio regulă nu le numea |
| `SEC-06` | Antiforgery, 401/403 fără redirect, chei API | Regulile erau numai în 08, secțiunea 8, și în instrucțiunea de backend |
| Checklist | Punctele pentru `NET-06`, `NET-07`, `NET-16`, `UI-05`, `UI-07`, `SEC-03`, `SEC-04`, `TST-09`, regulile noi și grupul „Livrare” (`GIT-02`, `GIT-04`, „Rămase de făcut”) | Reguli obligatorii fără punct de verificare |
| `NET-13` | Creat `.editorconfig` în rădăcina depozitului (DR3 din plan); activat `AnalysisMode` `Recommended` (DR6), cu regulile dezactivate și motivele lor în `.editorconfig`; regula spune acum unde se dezactivează o regulă de analiză | Regula cerea ambele, dar fișierul nu exista, iar nivelul nu era setat |
| `UI-01` | Adăugat Prettier în `src/Web/erp-web` (DR7): configurare, `npm run format`, verificare în `ci-web.yml` și în pre-commit; tot codul UI reformatat o dată | Regula îl cerea, dar proiectul avea numai ESLint |
| `SEC-04` | Dependabot săptămânal, PR-urile unite cel târziu lunar | Regula spunea „lunar”, iar `GIT-04` descrie PR-uri săptămânale |
| `SEC-04`, `GIT-04` | Scanarea dependențelor vulnerabile la fiecare livrare (`build/check-vulnerabilities.ps1`, pasul R9) și `npm audit` în `ci-web.yml`; reparate `cross-spawn` (critică) și `minimatch` în `package-lock.json` | Regula cerea blocarea livrării, dar nimic nu căuta vulnerabilitățile; prima rulare a găsit una critică |

## Revizuirea din 15.12.2026

Propusă de Claude, validată de Aurelian pe 15.12.2026. Punctele `NET-22`, `NET-23` și precizarea `SQL-16` vin din constatările lui Aurelian la revizuirea consumatorului `MergePartnerFinance` (N5.4, 14.12.2026): atomicitatea, utilizatorul `1` scris ca o constantă și indecșii pe `PartnerId`. Celelalte vin din lucrul la unificarea dublurilor (N5.3–N5.7).

| Regulă | Schimbare | Motiv |
| --- | --- | --- |
| `NET-22` | Consumatorii lucrează în tranzacția dispecerului și o cer explicit (`RequireTransaction`) | Atomicitatea mutărilor depindea tacit de apelant; garda e în C#, nu `@@TRANCOUNT` + `THROW` în SQL, pentru că lipsa tranzacției e o greșeală de programare |
| `NET-23` | Fără ID-uri literale; utilizatorul vine din context sau din eveniment, cu un test pe eveniment | `MergedBy > 0 ? MergedBy : 1` ascundea utilizatorul și un eveniment publicat fără el; încălcările rămase sunt în PLAN-NUCLEU, N14.10 |
| `SQL-16` | Indexul cuprinde coloanele de rol și coloanele spre `core` filtrate de proceduri, cu `CompanyId` în față | Coloanele plătitor, transportator, comisionar și altele nu aveau index, deși unificarea le filtrează |
| `NET-24` | Contractele de evenimente evoluează aditiv | `MergedBy` a fost adăugat cu valoarea implicită 0, iar mesajele vechi din outbox trebuie tratate |
| `SP-22` | Mutările în masă exclud explicit conflictele cu indecșii unici | Ofertele mutate la unificare loveau `UX_SupplierQuotation_Active` |
| `SP-23` (R) | Gardă de adâncime la CTE-urile recursive | Lanțurile `MergedIntoId` (N5.6); 12 CTE-uri recursive fără gardă, de revăzut în N14.11 |
| `SP-24` | Rapoartele și soldurile se citesc pe înregistrarea efectivă | Decizia D6 (13.12.2026), aplicată în N5.6–N5.7 |
| `MIG-04` | Ordinea de rulare din `Programmability` și dependențele dintre obiecte | O funcție nu poate folosi o vedere, pentru că funcțiile rulează înaintea vederilor |
| Checklist | Punctele pentru `NET-22`–`NET-24`, `SQL-16`, `SP-22`–`SP-24` | Reguli fără punct de verificare |

## Revizuirea din 03.12.2026

Propusă de Claude, validată de Aurelian pe 15.12.2026. Regulile au fost comparate cu codul existent; unde documentul rămăsese în urma practicii deja aplicate, regula descrie acum practica.

| Regulă | Schimbare | Motiv |
| --- | --- | --- |
| `SQL-01`, plajele de erori | Adăugată schema `fa` și plaja `65000–65999` | Modulul 02.15 Mijloace fixe le folosește deja (M1–M7); lipseau din listă |
| `SQL-05`, `SP-07`, `SQL-23` | TVP-urile se numesc `<schemă>.<Nume>List`, nu `tt_<Nume>`; vederile publicate pentru Raportare au prefixul `vw_`, cele interne `v_` | Toate cele 65 de tipuri tabelă existente folosesc `…List`; documentele 02.13, A7, V7, C5 definesc vederile `vw_` ca contract |
| `MIG-01`, `MIG-04`, `MIG-06` | Calea reală (`<proiect>/Database/{Migrations,Programmability,Seed}`), ordinea de execuție între module, locul datelor livrate | Calea veche (`Migrations/<modul>/`) nu mai corespundea; ordinea e cea din 08, 5.9 |
| `NET-01`, `NET-02`, exemplul | Proiectul `.Tests`, proiectele tehnice exceptate; organizarea pe zone funcționale cu endpoint-urile în `.Api` | Vechiul `NET-02` punea endpoint-ul lângă handler, în contradicție cu `NET-01` |
| `NET-04` | Permisiunile și modulul prin constantele modulului | Practica din cod (`PurchasingPermissions.*`) |
| `UI-02`, `UI-03`, `UI-06` | Structura reală din `src/Web/erp-web/src`, tipurile generate în `src/api/schema.d.ts`, traducerile în `src/i18n/ro.ts` | `src/modules/…` și `src/shared` nu există |
| `UI-09` | Contrastul scos (rămâne doar în `UI-16`, obligatoriu) | Dublare cu nivel diferit (R față de O) |
| `TST-03` | Varianta `ERP_TEST_SQL_SERVER` (server existent, fără Docker) și categoria `Integration` | Practica din `Erp.Testing.Sql` |
| `GIT-01`, `GIT-02`, `GIT-03`, `GIT-04` | Commit direct pe `main` pentru schimbări mici; formatul real al mesajelor (`<Modul> <parte>: …`, în română); revizuirea pentru orice schimbare; CI și la push pe `main` | Istoricul Git nu folosește Conventional Commits, iar `ci.yml` rulează și la push |
| `SEC-02` | Adăugată licența Syncfusion între secrete | Regula din 07 Stack tehnologic (`ST4`) |
| Checklist | Adăugate `SP-16`/`SP-18`, `MIG-04`–`MIG-06`, `NET-09`/`NET-10`, `UI-03`/`UI-06`/`UI-11`/`UI-12`, `SEC-01`/`SEC-05`, vederile `vw_`, sub-plajele pe părți | Reguli obligatorii fără punct de verificare |
