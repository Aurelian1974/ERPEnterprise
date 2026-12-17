# Bune practici · Teste (`TST-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: scrierea și rularea testelor: xUnit, integrare SQL, arhitectură, Playwright, Vitest, Pester.
- Versiune țintă: .NET 10 (xUnit), Vitest, Playwright, Pester 5.5+
- Reguli legate: [Git și livrare](../00_Proces/Git_Livrare.md) (`GIT-04`), [migrații](../01_SQLServer/Migrations.md) (`MIG-07`), testele de conformitate fiscală (`TST-06`, în [fiscal](../05_ERP_Domain/Fiscal_eFactura_SAFT.md)). Serverele de test, rularea integrării și mediul end-to-end: [anexa de rulare](../00_Proces/Verificari_Rulare.md), secțiunile 3 și 4.

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md) (pipeline-ul comenzilor: flux 4.1; criteriile A1–A22: secțiunea 12); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `TESTE.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie se adaugă la a doua parte a pasului T5 din [plan](../PLAN-STANDARDE.md).

## TST-01 — Fiecare criteriu de acceptare dintr-un document de modul are cel puțin un test automat care îl numește
- Nivel: O
- Detalii: Fiecare criteriu de acceptare dintr-un document de modul (de exemplu A1–A22 din 02.01) are cel puțin un test automat care îl numește (`[Trait("Criteriu", "02.01-A2")]`).
- Motiv: Altfel nu se poate spune care criterii sunt acoperite și care sunt doar presupuse.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `[Trait("Criteriu", "02.01-A2")]`
- Verificare: manual la revizuire

## TST-02 — Teste unitare pentru calcule și reguli pure, rapide, fără bază de date
- Nivel: O
- Detalii: Teste unitare (xUnit) pentru calcule și reguli pure: rotunjiri, TVA, validatori, conversii UM, reguli de stare. Rapide, fără bază de date.
- Motiv: Rotunjirile, TVA-ul și regulile de stare au multe cazuri-limită, care se acoperă ieftin numai fără bază.
- Sursă: MS-UNITTEST
- Verificare: manual la revizuire

## TST-03 — Teste de integrare pe SQL Server real, cu migrațiile aplicate: drumul bun și fiecare `THROW` al fiecărei proceduri
- Nivel: O
- Detalii: Teste de integrare pe SQL Server real, cu migrațiile aplicate: fiecare procedură stocată are cel puțin un test pe drumul bun și unul pe fiecare eroare `THROW`. Serverul vine din `Erp.Testing.Sql` (un container sau un server existent), niciodată o bază în memorie sau SQLite. Testele de integrare poartă `Category=Integration`, cele de volum în plus `Category=Volume`, cele cu praguri de timp strânse în plus `Category=Performance`; pragurile rămân cele din criterii. Serverele, variabilele de mediu și rularea: [anexa de rulare, secțiunea 3](../00_Proces/Verificari_Rulare.md).
- Motiv: O bază în memorie nu are collation, blocări, `THROW` sau proceduri, deci testul ar trece pe altceva decât rulează la client.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Verificare: integrarea SQL din `build/eod.ps1` (`GIT-04`)

## TST-04 — Teste de arhitectură pentru granițele modulelor, SQL-ul din `Application` și permisiunile declarate
- Nivel: O
- Detalii: Teste de arhitectură (NetArchTest, `Erp.Architecture.Tests`): modulele nu se referențiază decât prin `.Contracts`, `Application` nu conține SQL, toate comenzile au permisiune declarată.
- Motiv: Granițele care nu sunt verificate automat se erodează cu fiecare scurtătură.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: testele unitare din `build/eod.ps1` (`Erp.Architecture.Tests`)

## TST-05 — Teste de concurență pentru zonele critice: numerotare, stoc, solduri, outbox
- Nivel: O
- Detalii: Teste de concurență pentru zonele critice: numerotare, stoc, solduri, outbox (de exemplu 02.01-A2, A8).
- Motiv: Greșelile de concurență nu apar la rularea pe un singur fir.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## TST-07 — Numele testului spune scenariul și rezultatul, iar datele de test se construiesc cu metode ajutătoare
- Nivel: R
- Detalii: Numele testului e o propoziție în engleză, cu `_` între cuvinte, care spune scenariul și rezultatul așteptat. Datele de test se construiesc cu metode ajutătoare ale clasei sau ale fixture-ului (`Copy(…)`, `Update(…)`), nu cu scripturi SQL lungi copiate. Forma în trei părți din `MS-UNITTEST` (metoda, scenariul, rezultatul) nu se folosește: testele trec prin MediatR, deci numele metodei testate nu spune nimic în plus.
- Motiv: Un test se citește ca o specificație numai dacă pregătirea e scurtă și numele spune ce se așteaptă.
- Sursă: MS-UNITTEST
- Corect: `Saving_needs_the_current_version`; `await Send(Copy(existing) with { Name = "Alt nume" })`
- Greșit: Scripturi SQL lungi copiate între teste; `Test1`
- Verificare: manual la revizuire

## TST-08 — Teste end-to-end la un flux de ecran schimbat și la un ecran nou, cu suita completă înainte de kit
- Nivel: R
- Detalii: Un pas care schimbă un flux din ecran sau creează un ecran nou are un test end-to-end (Playwright) pentru acel flux, nou sau adaptat, rulat înainte de revizuire. Suita completă rulează înainte de fiecare kit. Calculele, procedurile și documentația rămân la testele unitare și de integrare. Rulează local, în mediul Docker separat pornit de `build/test-e2e.ps1`, fără să atingă baza de dezvoltare și fără apeluri spre servicii reale (ANAF, email). Mediul: [anexa de rulare, secțiunea 4](../00_Proces/Verificari_Rulare.md).
- Motiv: Testele prin browser sunt lente și sensibile la schimbări de ecran, deci se fac numai unde se schimbă ce vede și face utilizatorul. Defectele care apar numai în browser (linkul de resetare a parolei deschis din webmail, G48) nu se văd în celelalte teste.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026; forma actuală, hotărâtă de Aurelian pe 17.12.2026
- Verificare: manual la revizuire

## TST-10 — Logica de interfață fără server are teste Vitest; scripturile de build cu logică proprie au teste Pester
- Nivel: R
- Detalii: Logica de interfață care nu cere server (formatare, scheme Zod, garda modificărilor nesalvate, regulile temei `UI-14`) are teste Vitest în `src/Web/erp-web`, rulate de `ci-web.yml`. Scripturile de build cu logică proprie (`build/*.psm1`) au teste Pester (`build/tests/*.Tests.ps1`), rulate de `build/eod.ps1` înainte de commit.
- Motiv: Formatarea, schemele de validare și scripturile de livrare se strică la fel de ușor ca backend-ul.
- Sursă: DECIZIE-PROPRIE: practica existentă, regulă validată de Aurelian pe 15.12.2026 (DR5)
- Verificare: `ci-web.yml` (Vitest), `build/eod.ps1` (Pester)

## TST-09 — Testele de integrare rulează pe o bază creată exact ca la client, pe un server case sensitive cu alt collation decât baza
- Nivel: O
- Detalii: Testele de integrare rulează pe o bază creată exact ca la client (`Latin1_General_100_CS_AS_SC_UTF8`, de installer sau de același cod), pe un server SQL case sensitive cu alt collation decât baza (`SQL_Latin1_General_CP1_CS_AS`, cel al containerului de test), ca greșelile de majuscule și conflictele cu `tempdb` să apară la integrarea SQL (`GIT-04`), nu la client. Serverele case insensitive nu se testează: installer-ul le refuză (08, C-21, D33; decizia lui Aurelian, 09.12.2026).
- Motiv: Greșelile de majuscule și conflictele cu `tempdb` trebuie să apară la integrare, nu la client.
- Sursă: DECIZIE-PROPRIE: decizia lui Aurelian din 14.11.2026 (baza case sensitive), cu serverele case insensitive scoase pe 09.12.2026
- Verificare: serverele din `build/test-sql.ps1` ([anexa de rulare](../00_Proces/Verificari_Rulare.md), secțiunea 3)
