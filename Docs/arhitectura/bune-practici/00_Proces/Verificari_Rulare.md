# Bune practici · Cum rulează verificările și testele (anexă)

Parte din [Bune practici](../BUNE_PRACTICI.md). Nu are reguli: descrie ce fac acum scripturile de livrare și de test. La o schimbare a lor se actualizează această anexă, nu textul regulilor [`GIT-04`, `GIT-06`](Git_Livrare.md) și [`TST-03`, `TST-08`](../02_CSharp/Testing.md). Mutată pe 15.12.2026 din `GIT_CI.md` (secțiunile 2–3) și `TESTE.md` (secțiunile 2–3), fără schimbări de conținut.

Trimiteri scurte: „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md).

## 1. Cum rulează verificările (`GIT-04`)

Descrie ce fac scripturile acum; la o schimbare a lor se actualizează această secțiune, nu textul regulii. Serverele și categoriile de teste: secțiunea 3.

### 1.1 Livrarea: `build/eod.ps1 -Message "<rezumat>"`

Commitul se face local, înaintea scriptului; dacă au rămas modificări necomise, îl face scriptul, după verificări. Push-ul pe `main` îl face numai scriptul, după ce toate verificările au trecut. La un eșec, commitul rămâne local: se repară și se rulează din nou.

| Fel de livrare | Înainte de push | După push |
| --- | --- | --- |
| Obișnuită (fără comutatoare) | Compilare Release, teste unitare, teste Pester ale build-ului de kit, căutarea secretelor (`build/check-secrets.ps1`, `SEC-02`), scanarea dependențelor vulnerabile (`build/check-vulnerabilities.ps1`) | Integrarea SQL în fundal (`build/eod-sql.ps1`): SQL Server 2022, numai proiectele de teste atinse, fără testele de volum |
| `-WaitSql` | În plus, integrarea SQL a proiectelor atinse; un eșec oprește livrarea | — |
| `-AllSql` | Ca la livrarea obișnuită | Integrarea cu toate proiectele și cu testele de volum, în fundal |
| `-FullSql` | În plus, integrarea cu toate proiectele și cu testele de volum, pe SQL Server 2022 și pe SQL Server 2025 (copia serverului de dezvoltare); o dată pe zi | — |
| `-Kit` (`GIT-06`) | În plus, integrarea cu toate proiectele și cu testele de volum | Kitul din commitul trimis, verificarea lui (`PackagedKitTests`) și tagul |
| Kit pentru client (cu cheile de semnare) | Activează singur `-Kit` și `-FullSql`; refuză `-SkipTests` și `-SkipDockerSql` | Ca la `-Kit` |
| `-SqlTests` | În plus, integrarea pe serverul real al mașinii (`-Server valeria`); numai la cerere | — |

`-SkipDockerSql` sare integrarea din Docker (de exemplu la o schimbare numai de scripturi de build); `-SkipTests` sare toate testele. Niciunul nu se folosește la un kit pentru client.

### 1.2 Integrarea SQL de după push

- **Starea** e în `artifacts/test-sql/integrare.json` (`running`, `passed`, `failed`), jurnalul în `integrare.log`. Un eșec afișează un mesaj, iar livrarea următoare rulează integrarea înainte de push până trece. O integrare încă în curs e înlocuită de cea a livrării următoare.
- **Serverul:** implicit SQL Server 2022, versiunea minimă suportată (`build/test-sql.ps1 -Server ci`); cu `-FullSql` și SQL Server 2025 (`-Server dev`).
- **Selecția proiectelor** (`build/SqlTestSelection.psm1`), față de ultima integrare trecută: o schimbare într-un modul rulează testele lui și ale modulelor care depind de el în cod; Nucleul și fișierele comune de build le rulează pe toate; un script `.sql` adaugă testele installer-ului; documentația, interfața React, configurările și scripturile de livrare nu rulează nimic.
- **Limita selecției:** nu vede efectul unei schimbări SQL asupra testelor unui modul care nu depinde în cod de cel schimbat (aceeași bază, vederile `rpt`, evenimente). De aceea toate proiectele rulează obligatoriu la orice kit și, la cerere, cu `-AllSql` sau `-FullSql`.
- **Testele de volum** (`Category=Volume`: luna de 2 milioane de linii `02.02-C1-A10`, importul a 10.000 de parteneri `02.01-A18`, importul a 50.000 de facturi `02.02-F3-A13`) rulează la orice kit, cu `-AllSql` și cu `-FullSql`, nu la livrarea obișnuită. Criteriile și pragurile lor rămân neschimbate.
- **Durate orientative** (măsurate pe 22.12.2026): 1–2 minute pentru un modul, ~5 minute pentru toate modulele fără Setup, ~10 minute pentru integrarea completă, cu Setup și testele de volum. Limita e procesorul mașinii, nu discul și nu pornirea Docker.
- **Testele cu praguri de timp strânse** (`Category=Performance`, de exemplu `02.02-C1-A10` sub 100 ms) rulează la final, pe rând, nu în paralel cu celelalte containere.

### 1.3 GitHub și verificările dinaintea commitului

- `ci-web.yml` rulează automat la schimbările de UI (`npm audit` pentru vulnerabilități critice, lint, formatare Prettier, tipuri, folosirile greșite ale zecimalelor text (`npm run check:decimal`, `UI-05`), Vitest). O schimbare numai de documentație nu rulează CI.
- `ci.yml` (backend, installer, integrare SQL) rulează doar la cerere (`workflow_dispatch`).
- Dependabot (`.github/dependabot.yml`) deschide săptămânal PR-uri grupate pentru NuGet și npm și lunar pentru acțiunile GitHub (`SEC-04`). MediatR rămâne la 12.x (licența); Hangfire se actualizează manual, cu scriptul lui.
- Scanarea dependențelor vulnerabile (`SEC-04`): `build/check-vulnerabilities.ps1` rulează din `eod.ps1` înainte de push, pe toate pachetele NuGet (directe și tranzitive) și npm. O vulnerabilitate critică oprește livrarea; cele mai mici se afișează ca avertisment. O scanare care nu poate rula (fără rețea) oprește și ea livrarea.
- `.githooks/pre-commit` caută secrete la orice commit, în tot depozitul (`build/check-secrets.ps1`, `SEC-02`), rulează ESLint și Prettier pe fișierele UI din commit, verificările scripturilor SQL (`build/check-sql-scripts.ps1`: `MIG-01`, `MIG-02`) la orice `.sql` și verifică concordanța documentelor (`build/check-docs.ps1`: linkuri, intervalele de reguli din index, limitele de cuvinte și punțile din `.claude`) la orice `.md` din Bune practici, `.github`, `.claude`, `AGENTS.md` sau `CLAUDE.md`. Se activează o dată pe clonă: `git config core.hooksPath .githooks`.

## 2. Deciziile din spatele regulilor `GIT` și `TST-08`

| Dată | Decizie (Aurelian) | Regulă |
| --- | --- | --- |
| 20.11.2026 | Kit și tag la fiecare commit trimis pe GitHub; înlocuită pe 09.12.2026 | `GIT-06` |
| 29.11.2026 | CI împărțit după zonele atinse: `ci.yml` și `ci-web.yml`; documentația nu rulează CI | `GIT-04` |
| 05.12.2026 | Hook-ul `.githooks/pre-commit` | `GIT-04` |
| 09.12.2026 | Verificările backend rulează local, din `build/eod.ps1`, nu pe GitHub; `ci.yml` doar la cerere | `GIT-04` |
| 09.12.2026 | Livrarea obișnuită durează câteva minute, nu 20: integrarea SQL după push, în fundal, numai pe proiectele atinse | `GIT-04` |
| 09.12.2026 | Testele `Category=Performance` rulează la final, pe rând | `GIT-04` |
| 09.12.2026 | Kitul numai la cerere, cu integrarea completă înainte de commit și cu tag | `GIT-06` |
| 13.12.2026 | Testele de volum rulează la orice kit, cu `-AllSql` și cu `-FullSql`, nu la livrarea obișnuită (D7 din [planul Nucleului](../../02-module-principale/01-nucleu/PLAN-NUCLEU.md); înlocuiește decizia din 09.12.2026) | `GIT-04` |
| 17.12.2026 | Test end-to-end la pașii care schimbă un flux din ecran sau creează un ecran nou; suita completă înainte de fiecare kit; testele end-to-end rămân în afara lui `prepare-review.ps1` | `TST-08` |
| 22.12.2026 | Integrarea SQL mai scurtă: durate pe test, testele cu prag de timp numai în părțile de performanță, clasele de teste în paralel în containerul părții | `GIT-04` |
| 24.12.2026 | Commit local, apoi `build/eod.ps1`, care verifică și face push; `prepare-review.ps1` și `eod.ps1` repetă intenționat compilarea și testele, a doua rulare fiind ultima verificare înainte de `main` (R71) | `GIT-04` |

## 3. Serverul de test și rularea integrării (`TST-03`)

Descrie ce fac `Erp.Testing.Sql` și scripturile acum; la o schimbare a lor se actualizează această secțiune, nu textul regulii. Când rulează integrarea la livrare: secțiunea 1.

### 3.1 De unde vine serverul

| Variantă | Cum se alege | Observații |
| --- | --- | --- |
| Container implicit | Nimic de setat (Testcontainers) | SQL Server 2022, colația serverului `SQL_Latin1_General_CP1_CS_AS` (`SqlServerTestServer.DefaultCollation`). E considerat gata abia după repornirea pentru colație (colația cerută, aceeași oră de pornire 10 secunde) |
| Alt container | `ERP_TEST_SQL_IMAGE` (imaginea), `ERP_TEST_SQL_COLLATION` (colația serverului) | Folosit de `build/test-sql.ps1` |
| Server existent, fără Docker | `ERP_TEST_SQL_SERVER` | Operatorul cu autentificare Windows și sysadmin; orice colație a serverului, Windows sau Linux; baze `ERP_IT_*` recreate la fiecare rulare |

Pe un server existent, `Erp.Setup.Tests` rulează numai dacă serverul are autentificarea mixtă și SQL Agent pornit: creează login-uri SQL `erp_it_*` și joburi, iau folderele din folderul implicit de date al serverului (`SqlServerTestServer.DataFolder`) și, la pornire, șterg bazele, joburile și login-urile lor rămase de la rularea anterioară.

### 3.2 `build/test-sql.ps1`

Rulează proiectele de integrare, cu rezumat pe părți și jurnale în `artifacts/test-sql/<server>/`.

| `-Server` | Unde | Când |
| --- | --- | --- |
| `dev` (implicit) | Copie Docker a serverului de dezvoltare: SQL Server 2025 CU11 (imaginea RTM se blochează uneori la schimbarea colației), `SQL_Latin1_General_CP1_CS_AS`, SQL Agent; câte containere încap în memoria Docker (~2,5 GB fiecare) | În timpul zilei; la livrare cu `-FullSql` |
| `ci` | Container cu SQL Server 2022, versiunea minimă suportată, `SQL_Latin1_General_CP1_CS_AS` | Integrarea de la fiecare livrare |
| `valeria` | Serverul real al mașinii, pe rând | Numai la cerere, la sfârșitul zilei; și din `build/eod.ps1 -SqlTests`, care nu face commit dacă pică |

Integrarea acoperă deci două servere, ambele case sensitive: SQL Server 2022 și SQL Server 2025 CU11. Serverul `SQL_Latin1_General_CP1_CI_AS` a fost scos pe 09.12.2026 (`TST-09`).

- **Părțile.** Proiectele lungi sunt împărțite, echilibrat după duratele măsurate pe fiecare test: Setup pe clase în 5 părți (cele două construiri complete ale bazei de dezvoltare, crearea și reconstruirea, sunt în clase și părți diferite); Finance în Finanțe (trezoreria, criteriile `02.02-F*`) și Contabilitate; FixedAssets, Sales și Core în câte două jumătăți (clasele noi merg în a doua); Purchasing în 5 părți: două jumătăți fără notele de credit (clasele noi merg în a doua), apoi notele de credit în trei, după metode (împărțite automat). Părțile cele mai lungi la rularea anterioară pornesc primele (`artifacts/test-sql/<server>/durate.json`), iar imaginea se descarcă o singură dată.
- **Duratele pe test.** Fiecare rulare scrie `artifacts/test-sql/<server>/durate-teste.csv` (parte, clasă, test, secunde; cele mai lente întâi, numai testele trecute). Din el se reechilibrează părțile. Durata nu cuprinde baza clasei, care se restaurează înaintea primului test.
- **Clasele în paralel.** În proiectele modulelor (Core, Finance, Inventory, Purchasing, Sales, FixedAssets) serverul SQL e fixture de asamblare, deci fiecare clasă de teste e colecția ei și rulează în paralel cu celelalte în containerul părții, pe baza proprie: câte `-ClassThreads` deodată (implicit 4, trimis runner-ului ca `--max-threads`). Părțile de performanță și serverul `valeria` rămân cu o clasă odată; Setup, Auth și Integrations păstrează colecția comună (stare de server, respectiv puține clase).
- **Imaginea pregătită.** Scriptul folosește o imagine cu colația deja schimbată (`erp-test-sql:<server>-<imagine>`, creată o dată cu `docker commit`, `ERP_TEST_SQL_BAKED`): containerul pornește în câteva secunde, fără repornirea pentru `MSSQL_COLLATION`.
- **Baza-șablon.** Baza scripturilor curente se construiește o singură dată, într-o rulare de pregătire (`TemplateWarmupTests`), în volumul Docker `erp-test-sql-template-<server>` (`ERP_TEST_SQL_TEMPLATE_VOLUME`). De acolo o restaurează toate containerele și rulările următoare, cât timp scripturile bazei nu se schimbă (cheia șablonului: conținutul scripturilor și versiunea codului care le rulează). `-NoBake` revine la pregătirea pe container.
- **Categoriile.** Testele `Category=Volume` rulează numai la integrarea completă (fără `-NoVolume`; din `eod.ps1` la orice kit, cu `-AllSql` și cu `-FullSql`, `GIT-04`). Testele `Category=Performance` sunt scoase din părțile paralele și rulează la final, pe rând (părțile `<Proiect>-perf`: Finance, Inventory și, la integrarea completă, FixedAssets), ca măsurătoarea să nu includă încărcarea celorlalte containere. Un test cu prag de timp poartă `Category=Performance` chiar dacă e și de volum.

### 3.3 Baza fiecărui test

- Baza ERP completă (bootstrap, migrații, programabilitate, seed) se construiește o singură dată pe proiect de teste și se restaurează din backup pentru fiecare clasă (`SqlServerTestServer.CreateErpDatabaseAsync`), deci fiecare clasă are baza ei. Serverul pornește o singură dată, la prima bază cerută.
- Clasele rulează în paralel, iar ordinea testelor dintr-o clasă nu e garantată: un test nu se bazează pe ce a lăsat altul în bază și nici pe stare de proces setată de altă clasă (dublurile statice țin starea pe clasa de teste; licența QuestPDF se setează în fixture-ul bazei).
- În `Erp.Setup.Tests`, testele în care baza completă e doar pregătire (administratorul inițial, joburile, licența, verificările de hosting) o restaurează din același șablon; cele în care instalarea însăși e subiectul (instalare reluată, actualizare, migrări, baza de dezvoltare) o construiesc în continuare cu pașii installer-ului.
- Testele care verifică mecanismul installer-ului, nu scripturile modulelor (actualizarea cu revenire, „Repară”, instalarea reluată, sincronizarea bazei de dezvoltare fără datele demonstrative) folosesc un kit numai cu Nucleul și autentificarea (`TempKitDatabase.FromRepository("core", "ids")`, câteva sute de scripturi în loc de toate). `UpgradeIntegrationTests` instalează o singură dată pe clasă și readuce baza din backup pentru fiecare test.
- Scripturile tuturor modulelor rămân verificate de construirea bazei-șablon, de `MigrationRunnerIntegrationTests`, de `ReleasedKitUpgradeIntegrationTests` și de testul bazei de dezvoltare cu datele demonstrative.

### 3.4 Testul de actualizare (`MIG-07`)

`ReleasedKitUpgradeIntegrationTests` instalează baza din kitul publicat anterior (`ERP_TEST_PREVIOUS_KIT`), îi încarcă datele demonstrative ale versiunii lui (`ERP_TEST_PREVIOUS_SAMPLE_DATA`), o actualizează cu scripturile curente și cere aceeași schemă ca o instalare nouă (coloane, indecși, constrângeri, chei străine, obiecte programabile). `build/test-sql.ps1` (și `eod.ps1 -SqlTests`) dă kitul ultimei etichete dinaintea HEAD din `artifacts/ERP-<etichetă>-kit`; în `ci.yml` testul se sare.

### 3.5 `ci.yml` (numai la cerere)

Rulează fiecare proiect într-un job separat, în paralel; `Erp.Setup.Tests` e împărțit pe clase în 3 joburi, ultimul cu tot ce nu e în primele două. Nu mai rulează automat din 09.12.2026 (`GIT-04`).

## 4. Mediul end-to-end (`TST-08`)

`build/test-e2e.ps1` (`-Spec e2e/<fișier>.spec.ts`, `-Keep`) pornește în Docker un mediu separat de cel de dezvoltare:

| Componentă | Ce este |
| --- | --- |
| SQL Server | Ca serverul de dezvoltare: 2025 CU11, `SQL_Latin1_General_CP1_CS_AS`, portul 14330 |
| Baza | `ERP_DEV_E2E`, creată de `Erp.DevDatabase` cu datele demonstrative |
| Email | Mailpit (SMTP 1025, API și interfață pe 8025), ca server SMTP al instalării (`--dev-smtp`) |
| ANAF | WireMock (`erp-e2e-anaf`, `build/e2e-sim/anaf/mappings`; `Erp.DevDatabase --dev-anaf`): pentru orice CUI răspunde cu o firmă simulată, în forma reală v9 |
| Aplicația | `Erp.Host` pe `https://localhost:7190` și `Erp.Worker` |

- **Când:** testul pasului, cu `-Spec`, înainte de revizuire; suita completă, fără `-Spec`, înainte de `eod.ps1 -Kit`. `eod.ps1` și `prepare-review.ps1` nu le pornesc: rezultatul se scrie în cerința pasului și în raportul lui.
- **Durate măsurate (17.12.2026):** circa 2 minute un test, circa 7 minute suita completă (32 de teste), cu tot cu pregătirea mediului. Interfața se construiește în paralel cu crearea bazei.
- **Contractul API (`UI-03b`):** înaintea testelor rulează `npm run check:api`, care regenerează contractul de la Host într-un folder temporar și îl compară cu `openapi/erp-api.json` și `src/api/schema.d.ts`. La diferență testele nu mai pornesc: se rulează `npm run api` și se pun fișierele în commit.
- **Aplicația de dezvoltare** (`Erp.Host` din Debug) blochează compilarea: se oprește înainte sau testele rulează dintr-o copie a depozitului.
- Testele care trimit email verifică mesajul primit în Mailpit (`caughtEmails`, doar când `ERP_E2E_MAILPIT_URL` e dat).
- Testele care interoghează ANAF rulează doar cu simulatorul (`ERP_E2E_ANAF_SIMULATOR`), niciodată spre ANAF-ul real.
- Host-ul, Worker-ul și `Erp.DevDatabase` se conectează la container cu loginul `sa` din `ERP_DEV_SQL_PASSWORD` (`DevSqlLogin`), care există doar în build-ul Debug: kitul de producție (Release) rămâne doar cu autentificare Windows.
