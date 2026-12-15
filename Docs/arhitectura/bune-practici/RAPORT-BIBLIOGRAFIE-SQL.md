# Bune practici · Raportul bibliografiei SQL (pasul T4)

Parte din [planul restructurării](PLAN-STANDARDE.md), pasul T4, 15.12.2026. Confruntă regulile din [01_SQLServer](01_SQLServer/DatabaseDesign.md) cu sursele deschise din [SURSE.md](SURSE.md) și cu codul. Nu e o parte cu reguli: se retrage când deciziile din secțiunile 3–5 sunt luate. Confirmările (secțiunea 2) sunt aplicate; restul așteaptă decizia lui Aurelian (DS5).

## 1. Ce s-a citit

| Sursă | Cât | Observații |
| --- | --- | --- |
| `SOMMARSKOG-ERR` | Partea 1 integral; părțile 2 și 3 numai începutul (circa 40.000 de caractere fiecare) | Secțiunile „Retry Logic” și „Error Handling with Dynamic SQL” din partea 3 nu au fost citite: nu sprijină nicio concluzie de mai jos |
| `MS-INDEX`, `MS-LOCKING`, `MS-SQLSEC` | Integral (la `MS-LOCKING` fără ultimele rânduri, care numai trimit la ghidul de deadlock-uri) | |
| `OWASP-SQLI`, `MS-SEQUENCE` | Integral | |
| `DBUP` | Paginile Philosophy, Usage, Script Providers, Journaling, Transactions | Necitite: Variable Substitution, Logging, Preprocessors |

Necitite, deci fără efect asupra regulilor: cărțile (Ben-Gan, Davidson, Ambler și Sadalage), Aaron Bertrand, CIS Benchmark, Kimberly Tripp. Dacă una dintre ele contează pentru o regulă, e nevoie de pasajul dat de Aurelian.

## 2. Confirmări (aplicate: câmpul „Sursă” completat)

| Regulă | Sursă | Ce spune sursa |
| --- | --- | --- |
| `SP-02` | `SOMMARSKOG-ERR`, partea 1, „SET XACT_ABORT ON” | Procedurile încep întotdeauna cu `SET XACT_ABORT, NOCOUNT ON` |
| `SQL-13` | `MS-INDEX`, „Clustered index design guidelines” | O coloană `int` sau `bigint` nenulă, completată de `IDENTITY` și nemodificată, are toate proprietățile unei chei clustered bune (îngustă, unică, crescătoare, statică) |
| `SQL-14` | `MS-INDEX`, aceeași secțiune | O cheie `uniqueidentifier` e mai lată și nu e crescătoare decât generată secvențial |
| `SQL-18` | `MS-INDEX`, „Use included columns…”, „Database considerations” | Coloanele numai afișate se pun ca incluse; indecșii nu se creează speculativ |
| `SP-14` | `MS-LOCKING`, „Behavior when reading data” | Sub `READ_COMMITTED_SNAPSHOT`, citirile nu blochează actualizările |
| `SP-15` | `MS-LOCKING`, „Code guidelines” | Tranzacția cât mai scurtă; fără intrări de la utilizator în tranzacție |
| `SP-06` | `OWASP-SQLI`; `MS-SQLSEC`, „SQL injection risks” | SQL dinamic numai parametrizat; legarea argumentelor procedurii nu apără SQL-ul construit în ea; identificatorii vin dintr-o listă fixă |
| `SP-19` | `MS-SQLSEC`, „Identities and authentication”; `OWASP-SQLI`, „Least Admin Privileges” | Contul aplicației are drepturile minime, niciodată de administrator |
| `MIG-04` | `DBUP`, Journaling, „NullJournal” | Scripturile idempotente pentru funcții, vederi și proceduri rulează de fiecare dată, separat de cele rulate o dată |

În acord cu sursele, fără a fi numite de ele (sursa rămâne decizia proprie): `SQL-16c` (coloana din predicatul de egalitate stă prima în index), `SQL-09` (`nvarchar(max)` nu poate fi cheie de index), `SP-18` (concurența optimistă), `MIG-07` (actualizarea testată pe o copie a bazei reale).

## 3. Unde sursa spune altceva decât regula

**Decizii (Aurelian, 15.12.2026, DS14 și DS18):** B1 rămâne ca decizie proprie, scrisă în `SP-27`; B2 e aplicată în `SP-03`; B3 rămâne `@CompanyId`, cu verificare automată. B4 și B5 aplicate după recomandare (DS19).

| Nr. | Regulă | Ce spune sursa | Ce facem noi | Recomandare |
| --- | --- | --- | --- | --- |
| B1 | `SP-03`, `SP-04`, șablonul de procedură | `SOMMARSKOG-ERR`, partea 1: „ai nevoie și de `TRY…CATCH`, și de `SET XACT_ABORT ON`”; `CATCH` face mereu rollback, retrimite eroarea și întoarce o valoare nenulă | Fără `TRY…CATCH`: tranzacția e a pipeline-ului (`TransactionBehavior`), eroarea ajunge la client, care face rollback | Rămâne cum e, dar scris ca decizie proprie cu motiv în `SP-03`: procedura nu deține tranzacția, deci nu ea face rollback |
| B2 | `SP-03` (tiparul `@@TRANCOUNT` pentru joburi) | `SOMMARSKOG-ERR`, partea 2: `BEGIN`/`COMMIT` imbricate doar cresc și scad un contor; nu e nevoie de condiția „numai dacă nu există tranzacție” | Vezi C2: codul face deja ca sursa, nu ca regula | Regula se aliniază la cod și la sursă (C2) |
| B3 | `SP-25` | `MS-SQLSEC`, „Row-level protection”: Row-Level Security cu `SESSION_CONTEXT` pentru aplicațiile care folosesc un singur cont SQL | `@CompanyId` explicit în fiecare procedură, fără RLS | Rămâne `@CompanyId` (se vede în cod, se indexează, se testează); RLS ca a doua plasă se discută la documentul 06 Securitate |
| B4 | `SP-20` | `MS-SQLSEC`, „Column-level protection”: Always Encrypted pentru datele sensibile | Regula cere criptare pe coloană, cu detaliile lăsate documentului 06 | Mecanismul se alege la 06 Securitate, cu sursa aceasta în față |
| B5 | `SP-16` | `MS-LOCKING`, „Locking hints”: indicațiile de blocare nu sunt recomandate când „optimized locking” e activ (SQL Server 2025) | `WITH (UPDLOCK, ROWLOCK)` în 137 de locuri; nimic din cod nu activează „optimized locking” | Rămâne; de adăugat în `SP-16` că „optimized locking” nu se activează fără reanalizarea regulii. Ghidul nu tratează pierderea actualizării sub snapshot, deci `SP-16` rămâne decizie proprie |
| B6 | `MIG-05` | `DBUP`, Philosophy: o coloană se redenumește, nu se creează una nouă și se șterge cea veche | „Fără redenumiri de coloane folosite; se adaugă coloana nouă și se retrage cea veche” | Rămâne: sursa apără datele de uneltele care compară stări, regula noastră apără codul care încă rulează; nu se contrazic în practică |
| B7 | `SP-21` | `MS-SQLSEC`: tabele temporale și SQL Server Audit pentru urmărirea modificărilor | Trigger care refuză `UPDATE` și `DELETE` | Rămâne; sursa nu cere altceva, doar numește alternative |

## 4. Unde codul contrazice regula

Numărate pe 15.12.2026 în `src`, după textul scripturilor (1.623 de proceduri).

**Decizii (Aurelian, 15.12.2026):** C1 și C2 aplicate așa cum sunt recomandate (DS13, DS14 din [plan](PLAN-STANDARDE.md), pasul T4a); C3 se verifică prin teste, ca pas separat (DS15, T4b); C4 rămâne ca abatere scrisă (DS16). Rezultatul la C3 (pasul T4b): defect real în `core.usp_ItemVariant_Ensure` și `core.usp_ItemVariant_Generate`, corectat și acoperit de test; celelalte patru proceduri retrimit eroarea și sunt în regulă. Tabelul păstrează constatările de la data numărării. Îndreptare la C2: condiția `@@TRANCOUNT` apare în 23 de proceduri, din care 10 au și `BEGIN TRANSACTION`; 4 proceduri conțin `ROLLBACK` (trei dintre cele de la C3 și `fin.usp_JournalEntry_Insert`, care anulează până la un punct de salvare).

| Nr. | Regulă | Constatare | Recomandare |
| --- | --- | --- | --- |
| C1 | `SP-02` | Toate procedurile au `SET NOCOUNT ON`, dar numai 756 au `SET XACT_ABORT ON`; din celelalte 867, cel puțin 57 scriu în tabele | Se completează toate (obiecte `CREATE OR ALTER`, fără migrare) și se adaugă verificarea în `build/check-sql-scripts.ps1`. Alternativa: regula se restrânge la procedurile care scriu |
| C2 | `SP-03` | 172 de proceduri deschid tranzacție proprie (88 în `sales`, 55 în `fin`, 20 în `purch`, 6 în `core`, 2 în `ids`, 1 în `fa`), toate cu `XACT_ABORT ON`; numai 10 au condiția `@@TRANCOUNT` | Regula se rescrie după practică și după B2: o procedură cu mai multe scrieri poate deschide tranzacție proprie, necondiționat, cu `XACT_ABORT ON` și fără `ROLLBACK` propriu; pipeline-ul rămâne cel care hotărăște commitul |
| C3 | `SP-04`, B1 | 6 proceduri au `TRY…CATCH` care continuă după eroare (`core.usp_ItemVariant_Ensure`, `core.usp_ItemVariant_Generate`, `fin.usp_PaymentProposal_Save`, `fa.usp_FixedAssetCompany_Ensure`, `purch.usp_PurchaseSettings_Ensure`, `sales.usp_SalesSettings_Ensure`), de exemplu `IF ERROR_NUMBER() <> 547 THROW;`. După `SOMMARSKOG-ERR` (partea 2, „TRY-CATCH”), cu `XACT_ABORT ON` tranzacția rămâne compromisă și nu mai poate decât rollback | De verificat cu un test de integrare pe fiecare: ramura cu eroarea prinsă, în tranzacția pipeline-ului, urmată de o scriere. Nu am verificat dacă ramura e atinsă în practică; e posibil să fie un defect |
| C4 | `SQL-16c` | `IX_SalesOrder_Payer` și `IX_SDN_Payer` încep cu `PayerPartnerId`, nu cu `CompanyId` | De hotărât: excepție marcată (servesc unificarea pe toate firmele) sau index nou printr-o migrare |
| C5 | `SP-25` | 153 de excepții marcate (inventarul din planul revizuirii) | Nimic de făcut; amintit pentru întreg |

Fără abateri găsite: niciun `RAISERROR` (`SP-04`), niciun `NOLOCK` sau `READUNCOMMITTED`. Pentru `THROW` după o instrucțiune neîncheiată cu `;` am făcut numai o căutare aproximativă după text: cazurile văzute erau condiții `IF` pe mai multe rânduri, nu abateri, dar nu le-am parcurs pe toate.

## 5. Reguli noi propuse

**Decizie (Aurelian, 15.12.2026, DS17):** toate cinci validate și scrise ca reguli: P1 = `SP-26`, P2 = `SP-27`, P3 = `SQL-26` (cu `CompanyId` rămas primul), P4 = `SP-28` (restrânsă la joburi și migrații), P5 = `MIG-08`.

Fiecare ar primi următorul număr liber al prefixului, după validare.

| Nr. | Propunere | Nivel | Sursă | De ce la noi |
| --- | --- | --- | --- | --- |
| P1 | Instrucțiunea dinaintea lui `THROW` se încheie cu `;` | R | `SOMMARSKOG-ERR`, partea 1, „Using ;THROW”: fără `;`, eroarea se poate pierde în tăcere | Mii de `THROW` în proceduri; nu am găsit abateri (căutare aproximativă), regula le-ar ține așa |
| P2 | Fără `TRY…CATCH` care înghite o eroare într-o procedură apelată în tranzacție | O | `SOMMARSKOG-ERR`, partea 2, „TRY-CATCH” (tranzacția compromisă) | Cele 6 proceduri din C3 |
| P3 | Într-un index compus, coloanele din predicate de egalitate stau primele, apoi de la cea mai distinctă la cea mai puțin distinctă | R | `MS-INDEX`, „Column considerations” | Completează `SQL-16c` și `SQL-18` |
| P4 | Prelucrările în masă (completări la migrare, importuri, curățări) lucrează în loturi, ca o instrucțiune să nu treacă de 5.000 de blocări și să escaladeze la tabelă | R | `MS-LOCKING`, „Reduce locking and lock escalation” | `MIG-05` cere deja completarea în loturi, fără mărime; importurile de volum |
| P5 | Migrațiile rulează cu tranzacție pe script | O | `DBUP`, Transactions (implicit e fără tranzacție; strategia se alege explicit) | Așa e deja în `MigrationRunner` (`WithTransactionPerScript`); regula ar scrie practica |

Pentru pasul T7 (numerotare): `MS-SEQUENCE`, „Limitations”, spune că o secvență lasă goluri la rollback și că valorile din cache se pierd la o oprire neașteptată. În cod există `inv.seq_StockPosting` (`CACHE 100`) și secvența rezervărilor manuale; de verificat că niciun număr cu regim fiscal nu vine dintr-o secvență.

## 6. Reguli pe care sursele citite nu le ating

Rămân decizii proprii, fără ca asta să fie o problemă: denumirile (`SQL-01`–`SQL-06`), tipurile (`SQL-07`–`SQL-12`), collation-ul (`SQL-21`–`SQL-25`), indexul pe cheia străină (`SQL-16a`, pe care ghidul Microsoft nu îl pomenește), `SP-01`, `SP-05`, `SP-07`–`SP-13`, `SP-17`, `SP-22`–`SP-24`, `MIG-01`–`MIG-03`, `MIG-06`.
