# Bune practici · SQL Server: tranzacții, concurență și erori (`SP-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: proceduri care scriu, blochează sau semnalează erori; orice cod `THROW` nou.
- Versiune țintă: SQL Server 2022+
- Reguli legate: [proceduri](StoredProcedures.md), codurile stabile din C# (`NET-09`), consumatorii de evenimente (`NET-22`), `RowVersion` (`SQL-11`), outbox-ul (P8).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „07” = [Stack tehnologic](../../07-stack-tehnologic/STACK_TEHNOLOGIC.md); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `SQL_PROCEDURI.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie au fost adăugate la pasul T4, unde confirmă regula ([raport](../RAPORT-BIBLIOGRAFIE-SQL.md)).

## SP-03 — Tranzacția documentului o deține pipeline-ul; o procedură poate deschide una proprie, dar nu o anulează pe a apelantului
- Nivel: O
- Detalii: Tranzacția în care intră documentul, numărul, outbox-ul și auditul o deține `TransactionBehavior` din pipeline (02.01, flux 4.1) și numai el hotărăște commitul. O procedură cu mai multe scrieri poate deschide tranzacție proprie, necondiționat (`BEGIN TRANSACTION` … `COMMIT`), cu `SET XACT_ABORT ON` (`SP-02`): apelată din pipeline, perechea doar crește și scade contorul tranzacțiilor; apelată singură (job, lucrător), face scrierile atomice. Condiția `@@TRANCOUNT` nu e necesară. Procedura nu face `ROLLBACK` al tranzacției apelantului: la eroare dă `THROW` (`SP-04`), iar anularea o face `XACT_ABORT`; o anulare parțială se face numai până la un punct de salvare propriu (`SAVE TRANSACTION`) și numai pe o ramură fără eroare: după o eroare, tranzacția e compromisă și nu se mai poate anula parțial. O procedură care are sens numai în tranzacția documentului o cere (`IF @@TRANCOUNT = 0 THROW …`, ca `core.usp_NumberSeries_Next`).
- Motiv: Documentul, numărul, outbox-ul și auditul trebuie să intre în aceeași tranzacție. Un `ROLLBACK` făcut de procedură ar încheia tranzacția pipeline-ului fără știrea lui (eroarea 266), iar codul C# ar rămâne cu o tranzacție deja anulată.
- Sursă: DECIZIE-PROPRIE: rescrisă pe 15.12.2026 după practica din cod (172 de proceduri cu tranzacție proprie), validată de Aurelian; contorul tranzacțiilor imbricate e descris în SOMMARSKOG-ERR, partea 2
- Corect: `SET XACT_ABORT ON; BEGIN TRANSACTION; UPDATE …; INSERT …; COMMIT TRANSACTION;`
- Greșit: `IF @Eroare = 1 BEGIN ROLLBACK TRANSACTION; RETURN; END` într-o procedură apelată din pipeline
- Verificare: manual la revizuire


## SP-04 — Erorile de business se semnalează cu `THROW` și un cod din plaja modulului
- Nivel: O
- Detalii: Erorile de business se semnalează cu `THROW 5xxxx, N'mesaj', 1;` folosind un cod din plaja modulului (tabelul de la sfârșitul fișierului; nu se deduce din ordinea modulelor). Codul e mapat în C# la o eroare cu cod stabil (`NET-09`). Fără `RAISERROR`, fără coduri de retur pentru erori. În mesajul lui `THROW`, `%` se scrie `%%`; mesajul dat prin variabilă trece prin `core.fn_ThrowMessage`, într-o variabilă `nvarchar(2048)`.
- Motiv: Codul e singura legătură stabilă dintre eroarea din SQL și mesajul afișat utilizatorului (`NET-09`). `THROW` citește `%` ca început de format: nedublat, semnul se pierde sau mesajul ajunge gol.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `THROW 52003, N'Doar o ciornă poate fi validată.', 1;`
- Greșit: `RAISERROR(…)`, `RETURN -1`, un cod din plaja altui modul
- Verificare: teste de integrare pe fiecare `THROW` (`TST-03`); `build/check-sql-scripts.ps1` pentru `%` nedublat în mesajele fixe și pentru mesajele variabile care nu trec prin `core.fn_ThrowMessage`

## SP-14 — Baza de date rulează cu `READ_COMMITTED_SNAPSHOT ON`
- Nivel: O
- Detalii: Baza de date rulează cu `READ_COMMITTED_SNAPSHOT ON`: citirile nu blochează scrierile și nu sunt blocate de ele. Se setează la instalare.
- Motiv: Citirile nu blochează scrierile și nu sunt blocate de ele.
- Sursă: MS-LOCKING
- Verificare: installer-ul o setează la instalare (08)

## SP-15 — Tranzacțiile sunt scurte: fără apeluri HTTP, fișiere sau așteptări de utilizator în interiorul lor
- Nivel: O
- Detalii: Tranzacțiile sunt scurte: fără apeluri HTTP, fișiere sau așteptări de utilizator în interiorul lor. Ce iese în afară (e-Factura, email) pleacă prin outbox după commit (P8).
- Motiv: Blocările ținute cât durează un apel extern îi opresc pe ceilalți utilizatori, iar efectul extern nu se poate anula la rollback.
- Sursă: MS-LOCKING
- Verificare: manual la revizuire

## SP-16 — Citirea care precede o actualizare a aceluiași rând îl blochează, iar ordinea de blocare e mereu aceeași
- Nivel: O
- Detalii: Citirea care precede o actualizare a aceluiași rând (sold, stoc, serie) folosește `WITH (UPDLOCK, ROWLOCK)` sau se face direct prin `UPDATE ... OUTPUT`. Ordinea de blocare e mereu aceeași (de exemplu articole sortate după `ItemId`), ca să evităm deadlock-urile. „Optimized locking” (SQL Server 2025) nu se activează pe baza ERP fără reanalizarea acestei reguli: ghidul Microsoft nu recomandă indicațiile de blocare când e activ.
- Motiv: Sub snapshot, două tranzacții pot citi aceeași valoare veche și pot scrie amândouă pe baza ei.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026; nota despre „optimized locking” după MS-LOCKING, validată pe 15.12.2026
- Corect: `SELECT @Status = Status, @Version = RowVersion FROM inv.Recall WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;` sau `UPDATE … OUTPUT`
- Greșit: `SELECT` fără blocare, urmat de `UPDATE` cu valoarea calculată
- Verificare: manual la revizuire; testele de concurență pentru numerotare, stoc, solduri și outbox (`TST-05`)

## SP-17 — Deadlock-ul și expirarea de blocare se reîncearcă automat de 3 ori în pipeline
- Nivel: O
- Detalii: Deadlock-ul (eroarea 1205) și expirarea de blocare se reîncearcă automat de 3 ori în pipeline, cu așteptare scurtă; după aceea eroarea ajunge la utilizator ca „resursă ocupată, reîncercați”.
- Motiv: Sunt erori trecătoare, pe care utilizatorul nu le poate rezolva altfel decât reîncercând.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: comportamentul pipeline-ului (`TransactionBehavior`); manual la revizuire

## SP-18 — Concurența la editare se verifică prin `RowVersion`
- Nivel: O
- Detalii: Concurența la editare se verifică prin `RowVersion` (`SQL-11`): procedura de salvare primește versiunea citită și refuză (cod 409) dacă rândul s-a schimbat între timp.
- Motiv: Fără verificare, a doua salvare o suprascrie pe prima fără ca cineva să afle.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: testul de integrare al procedurii de salvare pe eroarea de versiune (`TST-03`)

## SP-22 — O mutare în masă exclude explicit rândurile care ar intra în conflict cu un index unic
- Nivel: O
- Detalii: O mutare în masă (`UPDATE` pe o coloană dintr-un index unic, inclusiv filtrat, de exemplu partenerul sau articolul la unificare) exclude explicit rândurile care ar intra în conflict (`NOT EXISTS` pe cheia unică) și spune ce se întâmplă cu ele (rămân pe vechea înregistrare); nu se bazează pe eroarea 2601/2627.
- Motiv: Eroarea 2601 sau 2627 ar anula toată mutarea din cauza unui singur rând.
- Sursă: DECIZIE-PROPRIE: revizuirea din 15.12.2026, validată de Aurelian
- Corect: `UPDATE … SET PartnerId = @KeptId WHERE PartnerId = @MergedId AND NOT EXISTS (SELECT 1 FROM … WHERE <cheia unică cu @KeptId>)`
- Greșit: `UPDATE` fără excludere, cu `TRY…CATCH` pe 2627
- Verificare: manual la revizuire

## SP-26 — Instrucțiunea dinaintea lui `THROW` se încheie cu `;`
- Nivel: R
- Motiv: `THROW` nu e cuvânt rezervat: după o instrucțiune neîncheiată, serverul îl poate citi ca parte a ei (de exemplu ca nume de tranzacție după `ROLLBACK TRANSACTION`), iar eroarea se pierde în tăcere.
- Sursă: SOMMARSKOG-ERR
- Corect: `ROLLBACK TRANSACTION; THROW;`
- Greșit: `ROLLBACK TRANSACTION` urmat pe rândul următor de `THROW`
- Verificare: `build/check-sql-scripts.ps1`, din hook-ul pre-commit și din `eod.ps1`, pentru `THROW` fără argumente (retrimiterea, singura care se pierde în tăcere; cu argumente, greșeala dă eroare la crearea procedurii)

## SP-27 — Procedurile nu prind erori ca să continue și nu au `TRY…CATCH` general
- Nivel: O
- Detalii: O procedură nu prinde o eroare cu `TRY…CATCH` ca să meargă mai departe: cu `XACT_ABORT ON` (`SP-02`), orice eroare din `TRY` lasă tranzacția apelantului compromisă, iar prima scriere de după dă eroarea 3930. Cazul „există deja” se tratează înainte, cu verificare sub blocare (`SP-16`) sau `INSERT … WHERE NOT EXISTS`. Procedurile nu au nici `TRY…CATCH` general cu `ROLLBACK`, cum cere sursa: tranzacția e a pipeline-ului (`SP-03`). Fără el, siguranța stă în cinci condiții: `XACT_ABORT ON` peste tot (`SP-02`), niciun `RAISERROR` (`SP-04`), nicio eroare înghițită (regula de față), niciun `ROLLBACK` al tranzacției apelantului (`SP-03`), orice apel de SQL dinamic (`sp_executesql`, `EXEC (@sql)`) într-un `TRY…CATCH` care retrimite eroarea cu `THROW;` (o eroare de sintaxă în SQL dinamic nu oprește procedura nici cu `XACT_ABORT ON`). Permis: un `CATCH` care traduce eroarea într-un cod din plaja modulului și o retrimite, sau care își anulează numai tranzacția proprie și retrimite eroarea.
- Motiv: O eroare înghițită într-o tranzacție deschisă face să pice scrierea următoare, cu un mesaj care nu arată cauza; un `ROLLBACK` general ar încheia tranzacția pipeline-ului fără știrea lui.
- Sursă: DECIZIE-PROPRIE: abatere de la SOMMARSKOG-ERR (care cere `TRY…CATCH` cu `ROLLBACK` în fiecare procedură), validată de Aurelian pe 15.12.2026; tranzacția compromisă e descrisă în aceeași sursă, partea 2
- Corect: `IF NOT EXISTS (SELECT 1 FROM purch.PurchaseSettings WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId) INSERT …`
- Greșit: `BEGIN TRY DELETE … END TRY BEGIN CATCH IF ERROR_NUMBER() <> 547 THROW; END CATCH; INSERT …`
- Verificare: manual la revizuire; ramura cu eroare a unei proceduri cu `CATCH` are test de integrare în tranzacție (`TST-03`)

## Plaje de coduri de eroare SQL per modul

(Fostul „Bune practici 8.3”.) Fiecare modul își împarte plaja pe părți în documentul modulului (de exemplu Stocuri S4 `54450–54549`); un cod nou se ia din sub-plaja părții, nu din altă parte a plajei.

| Modul | Plajă | Modul | Plajă |
| --- | --- | --- | --- |
| `core` | 50000–50999 | `wms` | 56000–56999 |
| `fin` | 51000–51999 | `tms` | 57000–57999 |
| `sales` | 52000–52999 | `mfg` | 58000–58999 |
| `purch` | 53000–53999 | `hr` | 59000–59999 |
| `inv` | 54000–54999 | `pos` | 60000–60999 |
| `intg` | 55000–55999 | `cons` | 61000–61999 |
| `rpt` | 62000–62999 | `crm` | 63000–63999 |
| `ids` | 64000–64999 | `fa` | 65000–65999 |
