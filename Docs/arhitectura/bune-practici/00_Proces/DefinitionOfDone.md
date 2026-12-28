# Bune practici · Când e gata o schimbare (checklist de revizuire)

Parte din [Bune practici](../BUNE_PRACTICI.md). Se folosește la încheierea oricărui pas, la revizuirea unei schimbări de cod (`GIT-03`, [revizuirea](CodeReview.md)) și la validarea unui document de arhitectură. Fostul `CHECKLIST_REVIZUIRE.md`, mutat pe 15.12.2026; secțiunile lui 1 și 2 sunt acum 2 și 3.

## 1. Un pas e încheiat când

1. S-a făcut ce cere [cerința pasului](StepDefinition.md) și nimic în plus.
2. Verificările au trecut: cea mai mică verificare care acoperă schimbarea, apoi cele din `build/eod.ps1` (`GIT-04`, [cum rulează](Verificari_Rulare.md)).
3. Punctele atinse din secțiunea 2 sunt bifate; pentru un document, cele din secțiunea 3. Se bifează doar punctele atinse; textul complet al unei reguli e în partea ei.
4. Abaterile sunt marcate ca [excepții](Exceptii.md).
5. La un pas cu cod, [revizuirea](CodeReview.md) a dat `APROBAT`. Un pas numai de documentație nu trece prin agentul de revizuire.
6. S-a livrat: commit local, apoi `build/eod.ps1`, care verifică și face push pe `main` ([`GIT-02`, `GIT-04`](Git_Livrare.md)), iar integrarea SQL de după push a fost urmărită și raportată.

## 2. Pentru fiecare schimbare de cod

**SQL** ([schemă](../01_SQLServer/DatabaseDesign.md), [proceduri](../01_SQLServer/StoredProcedures.md), [migrații](../01_SQLServer/Migrations.md); toate fișierele în [index](../BUNE_PRACTICI.md))

- [ ] Schema nouă respectă denumirile, tipurile și cheile (`SQL-01`–`SQL-20`).
- [ ] SQL-ul e scris pentru baza case sensitive: identificatori exacți, `COLLATE DATABASE_DEFAULT` în `#t`, unicitate pe `CodeKey`, căutare pe `NameSearch` (`SQL-21`–`SQL-25`, `NET-21`).
- [ ] Procedurile au `NOCOUNT`, `XACT_ABORT`, erori cu `THROW` din plaja modulului, fără `SELECT *`, condiții SARGable (`SP-02`, `SP-04`, `SP-05`, `SP-09`); nicio eroare prinsă cu `TRY…CATCH` ca să se continue, niciun `ROLLBACK` al tranzacției apelantului, SQL dinamic numai în `TRY…CATCH` care retrimite (`SP-03`, `SP-27`); declanșatoarele noi au `SET NOCOUNT ON` (`SP-02`).
- [ ] Actualizările concurente blochează rândul și verifică `RowVersion` (`SP-16`, `SP-18`).
- [ ] Fiecare coloană filtrată de o procedură are index, inclusiv coloanele de rol și cele spre `core`, cu `CompanyId` în față (`SQL-16`); fiecare cheie străină nouă are index, în afara celor spre nomenclatoarele care nu se șterg (`SQL-16a`).
- [ ] Mutările în masă exclud conflictele cu indecșii unici; CTE-urile recursive au gardă; rapoartele pe partener sau articol citesc înregistrarea efectivă (`SP-22`–`SP-24`).
- [ ] Procedurile pe tabele pe firmă primesc `@CompanyId` și filtrează după el (`SP-25`).
- [ ] Procedurile, funcțiile și view-urile noi sau modificate explică în comentariul de la început cifrele de stare, fel sau tip pe care le folosesc (`SP-29`).
- [ ] Migrația e nouă, nu modifică una livrată, și e compatibilă în urmă; obiectele programabile sunt în `Programmability`, datele livrate în `Seed` (`MIG-01`, `MIG-02`, `MIG-04`–`MIG-06`); rularea cu tranzacție pe script nu se schimbă (`MIG-08`).

**Backend** ([structură](../02_CSharp/Architecture.md), [acces la date](../02_CSharp/DataAccess.md), [endpoint-uri](../02_CSharp/Api_Endpoints.md), [erori](../02_CSharp/ErrorHandling_Logging.md))

- [ ] Comanda are modul, permisiune și audit declarate; endpoint-ul e subțire (`NET-03`, `NET-04`).
- [ ] Handler-ul nu conține SQL și nu deschide conexiuni; tot I/O-ul e asincron, cu `CancellationToken` (`NET-06`, `NET-07`, `NET-16`).
- [ ] Clasele de acces construiesc comenzile cu `session.Proc`/`session.Sql` și parametrii de tip tabel cu `Tvp` (`Erp.Data`), nu de mână, iar zilele trec ca `DateOnly`, fără conversii manuale; DTO-ul se citește direct, fără rând intermediar care doar copiază coloanele (`NET-07`, `NET-08`).
- [ ] Sumele circulă în API ca text, citit înapoi cu `TextDecimal`, nu cu `decimal.Parse` scris de mână; firma și utilizatorul vin din context, nu din cerere (`NET-25`, `SEC-07`).
- [ ] Banii și cantitățile sunt `decimal`, rotunjite doar prin `IPrecisionService` (`NET-14`, `UI-05`).
- [ ] Evenimentele pleacă prin outbox, în aceeași tranzacție; nimic extern în tranzacție (`SP-15`).
- [ ] Consumatorii cer tranzacția dispecerului și nu deschid alta; contractele evenimentelor se schimbă aditiv (`NET-22`, `NET-24`).
- [ ] Niciun ID literal de utilizator, firmă sau rol; utilizatorul vine din context sau din eveniment (`NET-23`).
- [ ] Erorile de business au cod stabil și ajung ca ProblemDetails cu statusul corect și mesajul în `detail` (`NET-09`, `NET-10`).
- [ ] Lucrul de fundal își creează scope propriu și nu folosește `HttpContext` sau serviciile cererii; ora vine din `TimeProvider` (`NET-27`, `NET-15`).
- [ ] „Azi” pentru datele documentelor vine din ajutorul comun al zilei României, nu din data UTC sau din ora serverului; calculat în SQL, tot ca zi a României (`NET-29`); textele peste limita unui format fiscal se refuză, nu se taie (`NET-30`).

**Interfață** ([componente](../03_React/Components.md), [formulare](../03_React/Forms_Validation.md), [temă](../03_React/UI_DesignSystem.md), [TypeScript](../04_TypeScript/Types.md))

- [ ] Orice salvare are feedback, fără flicker la reîncărcare (`UI-11`, `UI-12`).
- [ ] Fișele nu pierd modificările nesalvate fără confirmare (`UI-18`).
- [ ] Nicio dezactivare ESLint fără regulă și motiv; efectele numai pentru sincronizări din afara React (`UI-01`, `UI-19`).
- [ ] Culorile vin din tokeni, nicio suprafață nu e albă, zonele se diferențiază și contrastul e calculat (`UI-13`–`UI-17`).
- [ ] Sumele nu se calculează cu `number`; acțiunile se ascund sau se dezactivează după permisiuni (`UI-05`, `UI-07`).
- [ ] Textele sunt în fișierul de traduceri; tipurile API sunt regenerate după o schimbare de contract (`UI-03`, `UI-06`).

**Teste și securitate** ([teste](../02_CSharp/Testing.md), [securitate](../02_CSharp/Security.md))

- [ ] Există teste pentru drumul bun, pentru fiecare eroare și pentru criteriile de acceptare atinse (`TST-01`, `TST-03`).
- [ ] Un flux de ecran schimbat sau un ecran nou are test end-to-end, rulat înainte de revizuire (`TST-08`).
- [ ] Nicio dată personală sau secret în jurnale, cod sau mesaje de eroare (`NET-18`, `SEC-02`).
- [ ] Intrările și fișierele încărcate sunt validate și limitate (`SEC-01`, `SEC-05`).
- [ ] Datele personale se citesc cu permisiunea dedicată și cu jurnal; nicio dependență cu vulnerabilitate critică cunoscută (`SEC-03`, `SEC-04`).
- [ ] Integrarea SQL a trecut pe baza case sensitive (`TST-09`, `GIT-04`).

**Livrare** ([Git și livrare](Git_Livrare.md))

- [ ] Mesajul de commit e în română și începe cu modulul și partea atinsă (`GIT-02`).
- [ ] Documentația direct afectată e actualizată, iar lista „Rămase de făcut” a părții e la zi (`AGENTS.md`).
- [ ] La un pas cu cod, raportul de revizuire are verdictul `APROBAT` ([revizuirea](CodeReview.md); de la pasul T9 din [plan](../PLAN-STANDARDE.md)), fiecare notă „neverificat” din el are un rezultat scris, iar `build/prepare-review.ps1 -Pas <identificator> -Verifica` iese cu 0 imediat înainte de commit.

## 3. Pentru fiecare document de arhitectură

(Fostul „Bune practici 8.2”.)

- [ ] Tabelele din secțiunea 7 (Schema SQL) respectă `SQL-01`–`SQL-25`; exemplele `CREATE TABLE` și procedurile respectă [șablonul de procedură](../01_SQLServer/StoredProcedures.md#șablon-de-procedură).
- [ ] Contractele din secțiunea 6 respectă `NET-01`, `NET-05`, `NET-14`, `NET-15`.
- [ ] Erorile de business ale modulului au sub-plaja de coduri SQL a fiecărei părți (din [plaja modulului](../01_SQLServer/Transactions_ErrorHandling.md#plaje-de-coduri-de-eroare-sql-per-modul)) și codurile stabile listate (`SP-04`, `NET-09`).
- [ ] Vederile publicate pentru Raportare au prefixul `vw_` și sunt declarate ca contract (`SQL-05`).
- [ ] Criteriile de acceptare pot fi testate automat (`TST-01`).
- [ ] Abaterile de la Bune practici sunt scrise explicit, cu motiv ([cum se aplică](../BUNE_PRACTICI.md#cum-se-aplică)).
