# Bune practici · Teste (`TST-`)

Parte din [Bune practici](BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo. Se citește la scrierea sau rularea testelor. Reguli legate: [Git și CI](GIT_CI.md) (`GIT-04`), [migrații](SQL_MIGRATII.md) (`MIG-07`).

Trimitere: „02.01” = [Nucleu](../02-module-principale/01-nucleu/NUCLEU.md), secțiunea 12 (criteriile A1–A22); „08” = [Instalare și actualizare](../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md).

## 1. Reguli

| ID | Nivel | Regulă |
| --- | --- | --- |
| `TST-01` | O | Fiecare criteriu de acceptare dintr-un document de modul (de exemplu A1–A22 din 02.01) are cel puțin un test automat care îl numește (`[Trait("Criteriu", "02.01-A2")]`). |
| `TST-02` | O | Teste unitare (xUnit) pentru calcule și reguli pure: rotunjiri, TVA, validatori, conversii UM, reguli de stare. Rapide, fără bază de date. |
| `TST-03` | O | Teste de integrare pe SQL Server real, cu migrațiile aplicate: fiecare procedură stocată are cel puțin un test pe drumul bun și unul pe fiecare eroare `THROW`. Serverul vine din `Erp.Testing.Sql` (un container sau un server existent), niciodată o bază în memorie sau SQLite. Testele de integrare poartă `Category=Integration`, cele de volum în plus `Category=Volume`, cele cu praguri de timp strânse în plus `Category=Performance`; pragurile rămân cele din criterii. Serverele, variabilele de mediu și rularea: secțiunea 2. |
| `TST-04` | O | Teste de arhitectură (NetArchTest, `Erp.Architecture.Tests`): modulele nu se referențiază decât prin `.Contracts`, `Application` nu conține SQL, toate comenzile au permisiune declarată. |
| `TST-05` | O | Teste de concurență pentru zonele critice: numerotare, stoc, solduri, outbox (de exemplu 02.01-A2, A8). |
| `TST-06` | O | Teste de conformitate fiscală pe fișiere de referință: XML-urile generate (e-Factura, SAF-T, declarații) se validează cu schemele și validatoarele oficiale ANAF, în versiunea actuală. |
| `TST-07` | R | Datele de test se construiesc cu builder-e (`APartner().WithVatPayer().Build()`), nu cu scripturi SQL lungi copiate. Numele testului spune scenariul: `Validate_WhenPeriodClosed_Returns409`. |
| `TST-08` | R | Teste end-to-end (Playwright) doar pentru fluxurile critice ale fiecărui modul (de exemplu: facturare cu trimitere la e-Factura simulată), nu pentru fiecare ecran. Rulează local, în mediul Docker separat pornit de `build/test-e2e.ps1`, fără să atingă baza de dezvoltare și fără apeluri spre servicii reale (ANAF, email). Mediul: secțiunea 3. |
| `TST-10` | R | Logica de interfață care nu cere server (formatare, scheme Zod, garda modificărilor nesalvate, regulile temei `UI-14`) are teste Vitest în `src/Web/erp-web`, rulate de `ci-web.yml`. Scripturile de build cu logică proprie (`build/*.psm1`) au teste Pester (`build/tests/*.Tests.ps1`), rulate de `build/eod.ps1` înainte de commit (propusă, 15.12.2026). |
| `TST-09` | O | Testele de integrare rulează pe o bază creată exact ca la client (`Latin1_General_100_CS_AS_SC_UTF8`, de installer sau de același cod), pe un server SQL case sensitive cu alt collation decât baza (`SQL_Latin1_General_CP1_CS_AS`, cel al containerului de test), ca greșelile de majuscule și conflictele cu `tempdb` să apară la integrarea SQL (`GIT-04`), nu la client. Serverele case insensitive nu se testează: installer-ul le refuză (08, C-21, D33; decizia lui Aurelian, 09.12.2026). |

## 2. Serverul de test și rularea integrării (`TST-03`)

Descrie ce fac `Erp.Testing.Sql` și scripturile acum; la o schimbare a lor se actualizează această secțiune, nu textul regulii. Când rulează integrarea la livrare: [Git și CI, secțiunea 2](GIT_CI.md#2-cum-rulează-verificările-git-04).

### 2.1 De unde vine serverul

| Variantă | Cum se alege | Observații |
| --- | --- | --- |
| Container implicit | Nimic de setat (Testcontainers) | SQL Server 2022, colația serverului `SQL_Latin1_General_CP1_CS_AS` (`SqlServerTestServer.DefaultCollation`). E considerat gata abia după repornirea pentru colație (colația cerută, aceeași oră de pornire 10 secunde) |
| Alt container | `ERP_TEST_SQL_IMAGE` (imaginea), `ERP_TEST_SQL_COLLATION` (colația serverului) | Folosit de `build/test-sql.ps1` |
| Server existent, fără Docker | `ERP_TEST_SQL_SERVER` | Operatorul cu autentificare Windows și sysadmin; orice colație a serverului, Windows sau Linux; baze `ERP_IT_*` recreate la fiecare rulare |

Pe un server existent, `Erp.Setup.Tests` rulează numai dacă serverul are autentificarea mixtă și SQL Agent pornit: creează login-uri SQL `erp_it_*` și joburi, iau folderele din folderul implicit de date al serverului (`SqlServerTestServer.DataFolder`) și, la pornire, șterg bazele, joburile și login-urile lor rămase de la rularea anterioară.

### 2.2 `build/test-sql.ps1`

Rulează proiectele de integrare, cu rezumat pe părți și jurnale în `artifacts/test-sql/<server>/`.

| `-Server` | Unde | Când |
| --- | --- | --- |
| `dev` (implicit) | Copie Docker a serverului de dezvoltare: SQL Server 2025 CU11 (imaginea RTM se blochează uneori la schimbarea colației), `SQL_Latin1_General_CP1_CS_AS`, SQL Agent; câte containere încap în memoria Docker (~2,5 GB fiecare) | În timpul zilei; la livrare cu `-FullSql` |
| `ci` | Container cu SQL Server 2022, versiunea minimă suportată, `SQL_Latin1_General_CP1_CS_AS` | Integrarea de la fiecare livrare |
| `valeria` | Serverul real al mașinii, pe rând | Numai la cerere, la sfârșitul zilei; și din `build/eod.ps1 -SqlTests`, care nu face commit dacă pică |

Integrarea acoperă deci două servere, ambele case sensitive: SQL Server 2022 și SQL Server 2025 CU11. Serverul `SQL_Latin1_General_CP1_CI_AS` a fost scos pe 09.12.2026 (`TST-09`).

- **Părțile.** Proiectele lungi sunt împărțite, echilibrat după duratele măsurate pe fiecare test: Setup pe clase în 5 părți (cele două construiri complete ale bazei de dezvoltare, crearea și reconstruirea, sunt în clase și părți diferite); Finance în Finanțe (trezoreria, criteriile `02.02-F*`) și Contabilitate; Purchasing în două jumătăți. Părțile cele mai lungi la rularea anterioară pornesc primele (`artifacts/test-sql/<server>/durate.json`), iar imaginea se descarcă o singură dată.
- **Imaginea pregătită.** Scriptul folosește o imagine cu colația deja schimbată (`erp-test-sql:<server>-<imagine>`, creată o dată cu `docker commit`, `ERP_TEST_SQL_BAKED`): containerul pornește în câteva secunde, fără repornirea pentru `MSSQL_COLLATION`.
- **Baza-șablon.** Baza scripturilor curente se construiește o singură dată, într-o rulare de pregătire (`TemplateWarmupTests`), în volumul Docker `erp-test-sql-template-<server>` (`ERP_TEST_SQL_TEMPLATE_VOLUME`). De acolo o restaurează toate containerele și rulările următoare, cât timp scripturile bazei nu se schimbă (cheia șablonului: conținutul scripturilor și versiunea codului care le rulează). `-NoBake` revine la pregătirea pe container.
- **Categoriile.** Testele `Category=Volume` rulează numai la integrarea completă (fără `-NoVolume`; din `eod.ps1` la orice kit, cu `-AllSql` și cu `-FullSql`, `GIT-04`). Testele `Category=Performance` sunt scoase din părțile paralele și rulează la final, pe rând (părțile `<Proiect>-perf`), ca măsurătoarea să nu includă încărcarea celorlalte containere.

### 2.3 Baza fiecărui test

- Baza ERP completă (bootstrap, migrații, programabilitate, seed) se construiește o singură dată pe proiect de teste și se restaurează din backup pentru fiecare clasă (`SqlServerTestServer.CreateErpDatabaseAsync`), deci fiecare clasă are baza ei.
- În `Erp.Setup.Tests`, testele în care baza completă e doar pregătire (administratorul inițial, joburile, licența, verificările de hosting) o restaurează din același șablon; cele în care instalarea însăși e subiectul (instalare reluată, actualizare, migrări, baza de dezvoltare) o construiesc în continuare cu pașii installer-ului.
- Testele care verifică mecanismul installer-ului, nu scripturile modulelor (actualizarea cu revenire, „Repară”, instalarea reluată, sincronizarea bazei de dezvoltare fără datele demonstrative) folosesc un kit numai cu Nucleul și autentificarea (`TempKitDatabase.FromRepository("core", "ids")`, câteva sute de scripturi în loc de toate). `UpgradeIntegrationTests` instalează o singură dată pe clasă și readuce baza din backup pentru fiecare test.
- Scripturile tuturor modulelor rămân verificate de construirea bazei-șablon, de `MigrationRunnerIntegrationTests`, de `ReleasedKitUpgradeIntegrationTests` și de testul bazei de dezvoltare cu datele demonstrative.

### 2.4 Testul de actualizare (`MIG-07`)

`ReleasedKitUpgradeIntegrationTests` instalează baza din kitul publicat anterior (`ERP_TEST_PREVIOUS_KIT`), îi încarcă datele demonstrative ale versiunii lui (`ERP_TEST_PREVIOUS_SAMPLE_DATA`), o actualizează cu scripturile curente și cere aceeași schemă ca o instalare nouă (coloane, indecși, constrângeri, chei străine, obiecte programabile). `build/test-sql.ps1` (și `eod.ps1 -SqlTests`) dă kitul ultimei etichete dinaintea HEAD din `artifacts/ERP-<etichetă>-kit`; în `ci.yml` testul se sare.

### 2.5 `ci.yml` (numai la cerere)

Rulează fiecare proiect într-un job separat, în paralel; `Erp.Setup.Tests` e împărțit pe clase în 3 joburi, ultimul cu tot ce nu e în primele două. Nu mai rulează automat din 09.12.2026 (`GIT-04`).

## 3. Mediul end-to-end (`TST-08`)

`build/test-e2e.ps1` (`-Spec e2e/<fișier>.spec.ts`, `-Keep`) pornește în Docker un mediu separat de cel de dezvoltare:

| Componentă | Ce este |
| --- | --- |
| SQL Server | Ca serverul de dezvoltare: 2025 CU11, `SQL_Latin1_General_CP1_CS_AS`, portul 14330 |
| Baza | `ERP_DEV_E2E`, creată de `Erp.DevDatabase` cu datele demonstrative |
| Email | Mailpit (SMTP 1025, API și interfață pe 8025), ca server SMTP al instalării (`--dev-smtp`) |
| ANAF | WireMock (`erp-e2e-anaf`, `build/e2e-sim/anaf/mappings`; `Erp.DevDatabase --dev-anaf`): pentru orice CUI răspunde cu o firmă simulată, în forma reală v9 |
| Aplicația | `Erp.Host` pe `https://localhost:7190` și `Erp.Worker` |

- Testele care trimit email verifică mesajul primit în Mailpit (`caughtEmails`, doar când `ERP_E2E_MAILPIT_URL` e dat).
- Testele care interoghează ANAF rulează doar cu simulatorul (`ERP_E2E_ANAF_SIMULATOR`), niciodată spre ANAF-ul real.
- Host-ul, Worker-ul și `Erp.DevDatabase` se conectează la container cu loginul `sa` din `ERP_DEV_SQL_PASSWORD` (`DevSqlLogin`), care există doar în build-ul Debug: kitul de producție (Release) rămâne doar cu autentificare Windows.
