# Bune practici · Teste (`TST-`)

Parte din [Bune practici](BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo. Se citește la scrierea sau rularea testelor. Reguli legate: [Git și livrare](00_Proces/Git_Livrare.md) (`GIT-04`), [migrații](01_SQLServer/Migrations.md) (`MIG-07`).

Trimitere: „02.01” = [Nucleu](../02-module-principale/01-nucleu/NUCLEU.md), secțiunea 12 (criteriile A1–A22); „08” = [Instalare și actualizare](../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md).

## 1. Reguli

| ID | Nivel | Regulă |
| --- | --- | --- |
| `TST-01` | O | Fiecare criteriu de acceptare dintr-un document de modul (de exemplu A1–A22 din 02.01) are cel puțin un test automat care îl numește (`[Trait("Criteriu", "02.01-A2")]`). |
| `TST-02` | O | Teste unitare (xUnit) pentru calcule și reguli pure: rotunjiri, TVA, validatori, conversii UM, reguli de stare. Rapide, fără bază de date. |
| `TST-03` | O | Teste de integrare pe SQL Server real, cu migrațiile aplicate: fiecare procedură stocată are cel puțin un test pe drumul bun și unul pe fiecare eroare `THROW`. Serverul vine din `Erp.Testing.Sql` (un container sau un server existent), niciodată o bază în memorie sau SQLite. Testele de integrare poartă `Category=Integration`, cele de volum în plus `Category=Volume`, cele cu praguri de timp strânse în plus `Category=Performance`; pragurile rămân cele din criterii. Serverele, variabilele de mediu și rularea: [anexa de rulare, secțiunea 3](00_Proces/Verificari_Rulare.md). |
| `TST-04` | O | Teste de arhitectură (NetArchTest, `Erp.Architecture.Tests`): modulele nu se referențiază decât prin `.Contracts`, `Application` nu conține SQL, toate comenzile au permisiune declarată. |
| `TST-05` | O | Teste de concurență pentru zonele critice: numerotare, stoc, solduri, outbox (de exemplu 02.01-A2, A8). |
| `TST-06` | O | Teste de conformitate fiscală pe fișiere de referință: XML-urile generate (e-Factura, SAF-T, declarații) se validează cu schemele și validatoarele oficiale ANAF, în versiunea actuală. |
| `TST-07` | R | Datele de test se construiesc cu builder-e (`APartner().WithVatPayer().Build()`), nu cu scripturi SQL lungi copiate. Numele testului spune scenariul: `Validate_WhenPeriodClosed_Returns409`. |
| `TST-08` | R | Teste end-to-end (Playwright) doar pentru fluxurile critice ale fiecărui modul (de exemplu: facturare cu trimitere la e-Factura simulată), nu pentru fiecare ecran. Rulează local, în mediul Docker separat pornit de `build/test-e2e.ps1`, fără să atingă baza de dezvoltare și fără apeluri spre servicii reale (ANAF, email). Mediul: [anexa de rulare, secțiunea 4](00_Proces/Verificari_Rulare.md). |
| `TST-10` | R | Logica de interfață care nu cere server (formatare, scheme Zod, garda modificărilor nesalvate, regulile temei `UI-14`) are teste Vitest în `src/Web/erp-web`, rulate de `ci-web.yml`. Scripturile de build cu logică proprie (`build/*.psm1`) au teste Pester (`build/tests/*.Tests.ps1`), rulate de `build/eod.ps1` înainte de commit. |
| `TST-09` | O | Testele de integrare rulează pe o bază creată exact ca la client (`Latin1_General_100_CS_AS_SC_UTF8`, de installer sau de același cod), pe un server SQL case sensitive cu alt collation decât baza (`SQL_Latin1_General_CP1_CS_AS`, cel al containerului de test), ca greșelile de majuscule și conflictele cu `tempdb` să apară la integrarea SQL (`GIT-04`), nu la client. Serverele case insensitive nu se testează: installer-ul le refuză (08, C-21, D33; decizia lui Aurelian, 09.12.2026). |
