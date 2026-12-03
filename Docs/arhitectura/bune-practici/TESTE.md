# Bune practici · Teste (`TST-`)

Parte din [Bune practici](BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo. Se citește la scrierea sau rularea testelor. Reguli legate: [Git și CI](GIT_CI.md) (`GIT-04`), [migrații](SQL_MIGRATII.md) (`MIG-07`).

| ID | Nivel | Regulă |
| --- | --- | --- |
| `TST-01` | O | Fiecare criteriu de acceptare dintr-un document de modul (de exemplu A1–A22 din 02.01) are cel puțin un test automat care îl numește (`[Trait("Criteriu", "02.01-A2")]`). |
| `TST-02` | O | Teste unitare (xUnit) pentru calcule și reguli pure: rotunjiri, TVA, validatori, conversii UM, reguli de stare. Rapide, fără bază de date. |
| `TST-03` | O | Teste de integrare pe SQL Server real, cu migrațiile aplicate: fiecare procedură stocată are cel puțin un test pe drumul bun și unul pe fiecare eroare `THROW`. Serverul vine din `Erp.Testing.Sql`: implicit un container (Testcontainers, SQL Server 2022); pe mașinile fără Docker, testele de modul pot folosi un server existent dat în `ERP_TEST_SQL_SERVER` (autentificare Windows, baze `ERP_IT_*` recreate la fiecare rulare), dar nu și `Erp.Setup.Tests`. Testele de integrare poartă `Category=Integration`. Baza ERP completă (bootstrap, migrații, programabilitate, seed) se construiește o singură dată pe proiect de teste și se restaurează din backup pentru fiecare clasă (`SqlServerTestServer.CreateErpDatabaseAsync`), deci fiecare clasă are baza ei; în CI fiecare proiect rulează într-un job separat, în paralel, iar `Erp.Setup.Tests` (care instalează baza de la zero în aproape fiecare test) e împărțit pe clase în 3 joburi, ultimul cu tot ce nu e în primele două (03.12.2026). Nu se folosesc baze în memorie sau SQLite în locul SQL Server. |
| `TST-04` | O | Teste de arhitectură (NetArchTest, `Erp.Architecture.Tests`): modulele nu se referențiază decât prin `.Contracts`, `Application` nu conține SQL, toate comenzile au permisiune declarată. |
| `TST-05` | O | Teste de concurență pentru zonele critice: numerotare, stoc, solduri, outbox (de exemplu 02.01-A2, A8). |
| `TST-06` | O | Teste de conformitate fiscală pe fișiere de referință: XML-urile generate (e-Factura, SAF-T, declarații) se validează cu schemele și validatoarele oficiale ANAF, în versiunea actuală. |
| `TST-07` | R | Datele de test se construiesc cu builder-e (`APartner().WithVatPayer().Build()`), nu cu scripturi SQL lungi copiate. Numele testului spune scenariul: `Validate_WhenPeriodClosed_Returns409`. |
| `TST-08` | R | Teste end-to-end (Playwright) doar pentru fluxurile critice ale fiecărui modul (de exemplu: facturare cu trimitere la e-Factura simulată), nu pentru fiecare ecran. |
| `TST-09` | O | Testele de integrare rulează pe o bază creată exact ca la client (`Latin1_General_100_CS_AS_SC_UTF8`, de installer sau de același cod), pe un server SQL cu collation implicit case insensitive (`SQL_Latin1_General_CP1_CI_AS`, cel din imaginea Docker), ca greșelile de majuscule și conflictele cu `tempdb` să apară în CI. |

Trimitere: „02.01” = [Nucleu](../02-module-principale/01-nucleu/NUCLEU.md), secțiunea 12 (criteriile A1–A22).
