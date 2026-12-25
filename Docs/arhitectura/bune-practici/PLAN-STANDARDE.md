# Bune practici · Planul restructurării standardelor și al revizuirii de către agent

Plan de lucru cerut de Aurelian pe 15.12.2026, pornit de la propunerea lui (`Docs/PLAN_Bune_practici.md`) și adaptat la ce există deja în depozit. Nu e o parte cu reguli: se citește numai când se lucrează la restructurare și se retrage când lista din secțiunea 7 e goală. [Planul revizuirii din 15.12.2026](PLAN-REVIZUIRE.md) rămâne separat, cu lista lui.

## 1. Scop

1. Regulile existente (124, în opt părți) trec în structura pe subiecte din propunere: o regulă pe bloc, cu motiv, sursă, exemplu corect și greșit și felul în care se verifică.
2. Fiecare arie se confruntă apoi cu bibliografia citită efectiv; ce spune altceva decât regulile noastre ajunge la Aurelian, nu direct în reguli.
3. Fiecare pas de lucru cu cod are o cerință scrisă și e verificat de un agent separat, numai cu drept de citire, înainte de a fi socotit încheiat (`GIT-03`).
4. Ce se poate verifica automat se verifică automat; câmpul „Verificare” al fiecărei reguli spune cum.

## 2. Decizii

| Nr. | Decizie | Stare |
| --- | --- | --- |
| DS1 | Se adoptă structura pe subiecte din propunere (foldere `00_Proces`–`05_ERP_Domain`, șablon de regulă, surse, agent de revizuire). | Aurelian, 15.12.2026 |
| DS2 | Identificatorii existenți se păstrează (`SQL-16` rămâne `SQL-16`); o regulă împărțită primește litere (`SQL-16a`), una nouă următorul număr liber al prefixului. Motiv: 2.432 de citări în depozit, în 873 de fișiere din `src` și 67 de documente. | Aurelian, 15.12.2026 |
| DS3 | Specificațiile (Nucleu, documentele de modul) rămân sursa pentru domeniu; `05_ERP_Domain` cuprinde reguli scurte de cod și trimiteri la ele, nu o a doua descriere. | Aurelian, 15.12.2026 |
| DS4 | Conținutul regulilor se mută, nu se rescrie: la migrare se schimbă numai forma. | Aurelian, 15.12.2026 |
| DS5 | Bibliografia vine după migrare, în trei categorii: confirmare (se completează sursa), conflict (decide Aurelian), regulă nouă (numai dacă situația există în cod, marcată „propus”). Sursele care nu pot fi deschise rămân `NEVERIFICAT` și nu dau reguli. | Aurelian, 15.12.2026 |
| DS6 | Folderele noi stau în `Docs/arhitectura/bune-practici/`, iar `BUNE_PRACTICI.md` rămâne indexul (55 de linkuri din alte documente duc la el). | Aurelian, 15.12.2026 |
| DS7 | Livrarea rămâne cea validată pe 09.12.2026: commit, push pe `main` și `build/eod.ps1` la fiecare pas. Interdicția de `git push` și ramura separată din propunere nu se preiau. Completată pe 24.12.2026 (R71): commit local, apoi `build/eod.ps1`, care verifică și face push. | Aurelian, 15.12.2026 |
| DS8 | Revizuirea de către agent e poartă obligatorie înainte de commit pentru pașii cu cod; pașii numai de documentație nu trec prin ea. | Aurelian, 15.12.2026 |
| DS9 | Excepția în cod păstrează forma existentă, generalizată la toate regulile: `<ID>, exceptie: <motiv>`. Cele 153 de comentarii `SP-25` rămân cum sunt. | Aurelian, 15.12.2026 |
| DS10 | După migrare, scrierea în fișierele de reguli din `00_Proces`–`05_ERP_Domain` se interzice agenților din permisiuni; indexul, planurile și `CHANGELOG.md` rămân editabile. | Aurelian, 15.12.2026 |
| DS11 | Cerința, diff-ul, jurnalul verificărilor și raportul de revizuire ale unui pas stau în `artifacts/review/<pas>/`, în afara Git; verdictul se trece în mesajul de commit. | Aurelian, 15.12.2026 |
| DS12 | Fișierele cu o singură regulă se păstrează sau se unesc cu vecinul după bibliografia fiecărei arii. | Aurelian, 15.12.2026 |
| DS13 | Toate procedurile primesc `SET XACT_ABORT ON`, iar `build/check-sql-scripts.ps1` refuză o procedură fără el (`SP-02`). | Aurelian, 15.12.2026 |
| DS14 | `SP-03` se rescrie după practică: tranzacție proprie permisă, necondiționat, fără `ROLLBACK` al tranzacției apelantului. | Aurelian, 15.12.2026 |
| DS15 | Cele 6 proceduri cu `TRY…CATCH` se verifică prin teste de integrare, ca pas separat (T4b); se corectează dacă defectul e real. | Aurelian, 15.12.2026 |
| DS16 | `IX_SalesOrder_Payer` și `IX_SDN_Payer` rămân cum sunt, ca abatere scrisă de la `SQL-16c`. Retrasă pe 24.12.2026 (R151): indecșii încep cu `CompanyId`. | Aurelian, 15.12.2026; retrasă de Aurelian, 24.12.2026 |
| DS17 | Regulile propuse P1–P5 sunt validate: `SP-26`, `SP-27`, `SQL-26` (cu `CompanyId` rămas primul), `SP-28` (restrânsă la joburi și migrații), `MIG-08`. | Aurelian, 15.12.2026 |
| DS18 | Izolarea pe firmă rămâne prin `@CompanyId` (`SP-25`), nu prin Row-Level Security, cu verificare automată în `build/check-sql-scripts.ps1`; procedurile rămân fără `TRY…CATCH` general (`SP-27`). | Aurelian, 15.12.2026 |
| DS19 | B4 și B5 după recomandarea raportului: mecanismul de criptare din `SP-20` se alege la 06 Securitate, cu `MS-SQLSEC` în față; `SP-16` spune că „optimized locking” nu se activează fără reanalizarea regulii. Ceilalți șase indecși ai unificării partenerilor de pe tabele pe firmă primesc aceeași abatere de la `SQL-16c` ca în DS16 (retrasă de Aurelian pe 24.12.2026, R151). `SP-04` rămâne neschimbată; `fin.usp_JournalEntry_Insert` și `fin.usp_JournalEntry_ReverseFromEvent` rămân cum sunt, ca excepție marcată (`-- SP-04, exceptie:`), pentru că un `THROW` ar compromite tranzacția în care consumatorul pune nota respinsă în coadă (C2, 4.1). | Aurelian, 15.12.2026 |
| DS20 | `SP-26` primește verificare automată în `check-sql-scripts`: un `THROW` fără argumente e precedat de `;` (sau de `BEGIN`, `CATCH`, `ELSE`). | Aurelian, 15.12.2026 |
| DS21 | Propunerile din lectura integrală a lui Sommarskog: D2 (a cincea condiție la `SP-27`: SQL dinamic în `TRY…CATCH` care retrimite), D3 (precizarea despre punctele de salvare în `SP-03`), D5 (`SET NOCOUNT ON` în declanșatoarele noi, la `SP-02`). | Aurelian, 15.12.2026 |
| DS22 | Câmpurile Motiv, Corect, Greșit și Verificare scrise de Claude la T3, T5 și T6 sunt validate fără corecturi, pe tabelul celor 133 de blocuri de reguli; motivul lui `UI-14` rămâne trimiterea la decizia din 20.11.2026. | Aurelian, 15.12.2026 |
| DS23 | Raportul bibliografiei C# (T5): toate punctele aprobate cu recomandările lui Claude. B1 și B2: `NET-10` aliniată la RFC 9457 (mesajul în `detail`, `type` = `about:blank`), cu 401 și 503. B3: `TST-07` rescrisă după practică. B4 și B6: nicio schimbare. B5: `ConfigureAwait(false)` rămâne obicei, fără regulă (recomandarea lăsa alegerea deschisă; Claude a ales varianta fără schimbare, de revăzut dacă Aurelian vrea regulă). C1 și P3: `NET-15` corectată și verificată la compilare. C2: excepție marcată în `CommandRunner`. P1 și P2: regulile `NET-27` (O) și `NET-28` (R). | Aurelian, 15.12.2026 |
| DS24 | Raportul bibliografiei React (T6): toate punctele aprobate cu recomandările lui Claude. B1: repornirea formularelor rămâne pe efect, strânsă în hook-ul comun `useFormReset`. B2 și B3: fără rescriere. B4: hotărârea la T11, cu `stylistic-type-checked` în măsurătoare. C1: cele 5 liste de căutare trecute pe `useQuery`. C2: un singur `useDebounced`. Forma excepției ESLint: `// eslint-disable-next-line <regulă> -- <motiv>`, verificată de `npm run check:disable`. P1–P3: regulile `UI-19`–`UI-21` (R). | Aurelian, 15.12.2026 |
| DS25 | Raportul domeniului ERP (T7): toate punctele aprobate cu recomandările lui Claude. A1 rămâne la Finanțe (4.3). A2: e-Factura se probează manual la serviciul de validare ANAF, iar testul cu Schematronul oficial vine la pasul de e-Factura din Vânzări. B1 și K2: regula nouă `NET-30`, aplicată. B3 și K1: regula nouă `NET-29`, aplicată prin ajutorul `RomaniaTime`. K3: fără regulă nouă. B2: de lămurit la specificația Vânzărilor. | Aurelian, 15.12.2026 |
| DS26 | Proba cu defecte plantate (T10): propunerile F1–F5 din [raportul probei](RAPORT-PROBA-REVIZUIRE.md) aprobate cu recomandările lui Claude. F1: criteriile cu test de integrare se trec în raport la „Dovedite după push”, fără comutator nou în `prepare-review.ps1`. F2 și F3: secțiunile „Note pentru apelant” și „Constatările rundei 1” în forma raportului. F4: încadrările pe severități confirmate, cu cazul testului defect. F5: fără recomandare în raport; Claude a ales ca limita să fie scrisă în câmpul Verificare al regulii `UI-03b`, iar verificarea automată să rămână punct de făcut. | Aurelian, 15.12.2026 |
| DS27 | Regulile ESLint cu tipuri (T11): varianta V2 din [raportul măsurării](RAPORT-MASURARE-ESLINT.md) (`recommended-type-checked` peste `strict`, plus `no-deprecated`, `no-unnecessary-boolean-literal-compare`, `no-unnecessary-template-expression`, `no-unnecessary-type-conversion`). Hook-ul de după editare rulează numai regulile fără tipuri; cele cu tipuri se verifică la commit, la revizuire și în CI. | Aurelian, 15.12.2026 |
| DS28 | Rândurile de refuz din `.claude/settings.json` rămân comentate pe durata sesiunii autonome „Rămase generale” (cererea lui Aurelian din 15.12.2026: „lasă comentate liniile din `.claude/settings.json`”). Urmarea, aleasă de Claude în sesiune și **de revăzut de Aurelian**: `check-docs` tratează refuzul comentat din lista `deny` ca avertisment (suspendat), iar refuzul șters rămâne problemă; fișierul `.claude/settings.json` nu se livrează cu pașii sesiunii. Lista unică a punctelor rămase e [Rămase generale](../RAMASE-GENERALE.md). | Cererea: Aurelian, 15.12.2026; urmarea: propunere aplicată |

## 3. Structura țintă

Față de propunere: folderul e sub `Docs/arhitectura/bune-practici/` (DS6); `README.md` este `BUNE_PRACTICI.md`; au apărut cinci fișiere (marcate „nou”), pentru că limita de 150 de linii nu lasă mai mult de circa 15 reguli într-un fișier și pentru că regulile `GIT` și procedurile de rulare nu aveau loc.

```
Docs/arhitectura/bune-practici/
  BUNE_PRACTICI.md      index: fișier → când se citește, prefixele, cum se aplică
  SURSE.md              bibliografia verificată
  CHANGELOG.md          tabelele de revizie, scoase din index
  _SABLON.md
  00_Proces/     StepDefinition, DefinitionOfDone, CodeReview, ReviewSeverity, ReviewReport,
                 Exceptii, AgentBoundaries, Git_Livrare (nou), Verificari_Rulare (nou, anexă)
  01_SQLServer/  Naming (nou), DataTypes (nou), DatabaseDesign, Collation (nou), IndexingStandard,
                 TSQLCoding, StoredProcedures, Transactions_ErrorHandling, Migrations, Security
  02_CSharp/     Architecture, Async, DataAccess, Api_Endpoints, ErrorHandling_Logging, Security, Testing
  03_React/      Components, State_DataFetching, Forms_Validation, UI_DesignSystem
  04_TypeScript/ Types, ApiContracts
  05_ERP_Domain/ Money_Rounding, Fiscal_eFactura_SAFT, Audit_Trail, Document_Numbering,
                 Posting_Immutability, Concurrency, Localization
.claude/agents/code-reviewer.md     numai Read, Grep, Glob
build/prepare-review.ps1            scrie diff-ul și jurnalul verificărilor unui pas
```

## 4. Formate

**Regula** (`_SABLON.md`; din T3 câmpurile sunt o listă cu liniuțe, `- Nivel: O`, ca să nu se lipească la afișare, și există câmpul opțional „Detalii”); fișierul are cel mult 150 de linii și începe cu „Se aplică la” și „Versiune țintă” (SQL Server 2022+, .NET 10, React 19, TypeScript 5.9):

```
## SQL-16a — <enunțul regulii, o propoziție>
Nivel: O | R
Motiv: <o propoziție>
Sursă: <ID din SURSE.md> | DECIZIE-PROPRIE: <motiv sau decizia lui Aurelian, cu dată>
Corect:   <exemplu scurt, din proiect>
Greșit:   <exemplu scurt>
Verificare: <analizor / regulă ESLint / test / script / manual la revizuire>
```

**Sursa** (`SURSE.md`): ID, titlu, autor, URL, autoritate (1 legislație și specificații oficiale, 2 documentația producătorului, 3 autori recunoscuți, 4 decizie proprie), data la care a fost deschisă. La conflict câștigă numărul mai mic, în afara unei decizii proprii scrise.

**Cerința unui pas**: ce se face (2–5 propoziții), criterii de acceptare verificabile, ce e în afara scopului, zonele vizate.

**Raportul de revizuire**: verdict `APROBAT` sau `RESPINS`, runda, constatări `[BLOCANT]`, `[MAJOR]`, `[MINOR]`, fiecare cu fișier și linie, ID-ul regulii sau defectul demonstrat și corecția propusă. Nicio constatare fără ID sau defect concret; „nicio constatare” e un rezultat valid. `RESPINS` la cel puțin un `BLOCANT` sau `MAJOR`. Agentul de revizuire nu repară nimic; după două runde respinse pasul ajunge la Aurelian. Ordinea: jurnalul verificărilor (compilare, teste, lint), cerința și nimic în plus, regulile fișierelor atinse, riscurile ERP (tranzacții, sume, migrații, securitate).

## 5. Inventar (15.12.2026)

### 5.1 Unde ajunge fiecare regulă

Repartizare de lucru; se confirmă la pasul fiecărei arii. O regulă are o singură definiție; celelalte fișiere o citează prin ID.

| Fișier țintă | Reguli proprii | Alt conținut mutat |
| --- | --- | --- |
| `01_SQLServer/Naming` | `SQL-01`–`SQL-06`, `SQL-22` | |
| `01_SQLServer/DataTypes` | `SQL-07`–`SQL-12` | |
| `01_SQLServer/DatabaseDesign` | `SQL-13`, `SQL-14`, `SQL-15`, `SQL-16d` (regulile simple în bază), `SQL-17`, `SQL-19` | |
| `01_SQLServer/Collation` | `SQL-21`, `SQL-23`, `SQL-24`, `SQL-25` | |
| `01_SQLServer/IndexingStandard` | `SQL-16a` (index pe cheia străină), `SQL-16b` (coloane de rol și spre `core`), `SQL-16c` (`CompanyId` în față), `SQL-18`, `SQL-26` | |
| `01_SQLServer/TSQLCoding` | `SP-05`, `SP-06`, `SP-08`–`SP-12`, `SP-23`, `SP-24`, `SP-28` | |
| `01_SQLServer/StoredProcedures` | `SP-01`, `SP-02`, `SP-07`, `SP-25`, `SP-29` | Șablonul de procedură |
| `01_SQLServer/Transactions_ErrorHandling` | `SP-03`, `SP-04`, `SP-14`–`SP-18`, `SP-22`, `SP-26`, `SP-27` | Plajele de coduri de eroare |
| `01_SQLServer/Migrations` | `MIG-01`–`MIG-08` | |
| `01_SQLServer/Security` | `SP-19`, `SP-20`, `SP-21` | |
| `02_CSharp/Architecture` | `NET-01`, `NET-02`, `NET-04`, `NET-05`, `NET-13`, `NET-20`, `NET-24` | Exemplul de caz de utilizare |
| `02_CSharp/Async` | `NET-16`, `NET-27`, `NET-28` | |
| `02_CSharp/DataAccess` | `NET-06`, `NET-07`, `NET-08`, `NET-22` | |
| `02_CSharp/Api_Endpoints` | `NET-03`, `NET-10`, `NET-26` | |
| `02_CSharp/ErrorHandling_Logging` | `NET-09`, `NET-11`, `NET-12`, `NET-18` | |
| `02_CSharp/Security` | `NET-17`, `NET-23`, `SEC-01`–`SEC-07` | |
| `02_CSharp/Testing` | `TST-01`–`TST-05`, `TST-07`–`TST-10` | |
| `03_React/Components` | `UI-02`, `UI-09`, `UI-12`, `UI-19` | |
| `03_React/State_DataFetching` | `UI-03a` (TanStack Query), `UI-10`, `UI-20`, `UI-21` | |
| `03_React/Forms_Validation` | `UI-04`, `UI-07`, `UI-11`, `UI-18` | |
| `03_React/UI_DesignSystem` | `UI-13`–`UI-17` | |
| `04_TypeScript/Types` | `UI-01` | |
| `04_TypeScript/ApiContracts` | `UI-03b` (tipuri generate din OpenAPI) | |
| `05_ERP_Domain/Money_Rounding` | `NET-14`, `NET-25`, `SP-13`, `UI-05`; citează `SQL-07` | Trimiteri: P7, precizia din Nucleu, criteriul A10 |
| `05_ERP_Domain/Localization` | `NET-15`, `NET-19`, `NET-21`, `UI-06`; citează `SQL-08`, `SQL-24`, `SQL-25` | |
| `05_ERP_Domain/Posting_Immutability` | `SQL-20`, `UI-08` | Trimiteri: P3, storno |
| `05_ERP_Domain/Fiscal_eFactura_SAFT` | `TST-06` | Trimiteri: 02.14 Integrări, declarațiile din Finanțe |
| `05_ERP_Domain/Audit_Trail` | Nicio regulă proprie; citează `SQL-19`, `SP-21`, `NET-04`, `SEC-03` | Trimiteri: auditul din Nucleu |
| `05_ERP_Domain/Document_Numbering` | Nicio regulă proprie; citează `TST-05` | Trimiteri: Nucleu 4.2, criteriile A2 și A3 |
| `05_ERP_Domain/Concurrency` | Nicio regulă proprie; citează `SQL-11`, `SP-16`–`SP-18`, `SP-22`, `TST-05` | |
| `00_Proces/Git_Livrare` | `GIT-01`–`GIT-06` | |
| `00_Proces/Verificari_Rulare` | — | `GIT_CI.md` secțiunile 2–3, `TESTE.md` secțiunile 2–3 (proceduri, nu reguli) |
| `00_Proces/DefinitionOfDone` | — | Checklist-ul de revizuire, ambele secțiuni |
| `00_Proces/Exceptii` | — | „Cum se aplică” punctul 3, comentariul `-- SP-25, exceptie:`, `SuppressMessage` cu `Justification` (`NET-13`) |
| `00_Proces/AgentBoundaries` | — | Limitele din `AGENTS.md` și din instrucțiunea installer-ului |
| `00_Proces/StepDefinition`, `CodeReview`, `ReviewSeverity`, `ReviewReport` | — | Conținut nou (secțiunea 4); `CodeReview` pornește de la `GIT-03` |
| `CHANGELOG.md` | — | Tabelele „Stare și istoric” și cele trei revizuiri din index |

Total: `SQL` 25, `SP` 25, `MIG` 7, `NET` 26, `UI` 18, `TST` 10, `GIT` 6, `SEC` 7 = 124 de reguli, toate repartizate. Se împart în litere: `SQL-16` (patru reguli într-o celulă) și `UI-03` (două).

### 5.2 Goluri

- **Fișiere cu o singură regulă azi:** `Async`, `Types`, `ApiContracts`, `Fiscal_eFactura_SAFT`. Rămân dacă bibliografia sau codul le dau reguli; altfel se unesc cu vecinul (DS12).
- **Fișiere de domeniu fără regulă proprie:** `Audit_Trail`, `Document_Numbering`, `Concurrency`. Sunt hărți: ce reguli se aplică temei și unde e specificația. Regulile candidate scoase din cod se marchează `DE CONFIRMAT`.
- **Conținut nou, fără echivalent:** cerința scrisă a pasului, severitățile, formatul raportului, agentul de revizuire, scriptul de pregătire, `SURSE.md`, câmpurile Motiv, Sursă, Corect/Greșit și Verificare pe fiecare regulă.

### 5.3 Ce există deja din propunere

| Propunerea cerea | Starea de azi |
| --- | --- |
| Analizoare .NET la nivel recomandat, avertismente ca erori, `.editorconfig` | Făcut (pașii R8 și R10 din planul revizuirii) |
| `tsc` strict cu `noUncheckedIndexedAccess` | Făcut; în plus `exactOptionalPropertyTypes` |
| `typescript-eslint` strict, `eslint-plugin-react-hooks`, versiune fixată | Configurația `strict` (fără verificarea tipurilor), versiunea 8.74.0 fixată; rămâne de măsurat `strict-type-checked` (pasul T11) |
| Hook de lint pe fișierul editat | Făcut (`.claude/hooks/eslint-edited-file.mjs`) |
| Un singur fișier cu reguli globale, importat în `CLAUDE.md` | `AGENTS.md` e sursa unică; `CLAUDE.md` îl importă și are în plus harta depozitului și comenzile (sub limita de 650 de cuvinte) |
| Instrucțiuni pe domenii și reguli `.claude` cu `paths` | Șase perechi, verificate de `build/check-docs.ps1` |
| Verificări înainte de commit | Hook-ul pre-commit și `build/eod.ps1` |

### 5.4 Ce se rupe la mutare și trebuie reparat în același pas

- **`build/check-docs.ps1`** citește regulile din rânduri de tabel (`` | `SQL-16` | O | ``) și părțile din tabelul indexului, numai din rădăcina folderului. Trebuie să citească și blocurile `## SQL-16a —` din subfoldere, altfel hook-ul pre-commit oprește commitul. Se adaptează în pasul T1, cu teste Pester (`TST-10`).
- **Linkuri din afara folderului:** 55 spre `BUNE_PRACTICI.md` (rămân valabile) și 13 spre celelalte părți (instrucțiunile din `.github`, `AGENTS.md`, câteva documente), plus ancorele `#4-șablon-de-procedură` și `#5-plaje-de-coduri-de-eroare-sql-per-modul`. Se actualizează când fișierul vechi dispare.
- **Instrucțiunile pe domenii** trimit la părțile vechi și la intervale de ID-uri; se actualizează pe măsura migrării, în limita de 400 de cuvinte.
- **„Corespondența cu secțiunile vechi”** din index primește a treia coloană: fișierul nou.

### 5.5 Unde propunerea contrazice ce e validat

| Propunerea | Ce e validat | Tratare |
| --- | --- | --- |
| Fără `git push`, ramură separată, oprire după fiecare fază | Livrare pe `main` cu `eod.ps1`, fără confirmare (09.12.2026) | DS7 |
| Agenții nu modifică standardele, `AGENTS.md`, `.claude/` | „Actualizează documentația direct afectată” (`AGENTS.md`) | DS10, la pasul T8 |
| Excepția în cod: `EXCEPTIE <ID>: <motiv>` | 153 de comentarii `-- SP-25, exceptie: …`; abaterile de schemă în documentul modulului | DS9 |
| ID-uri `<ARIE>-<SUBIECT>-<NNN>` | ID-urile existente | DS2 |
| `CLAUDE.md` cu o singură linie | `CLAUDE.md` cu harta și comenzile (DR2 din planul revizuirii) | Rămâne cum e |
| Folder `Pasi/` în depozit, cu `diff.patch` și jurnale | `.claude/work/` și `artifacts/`, ignorate de Git | DS11 |
| Nivel `OBLIGATORIU`/`RECOMANDAT` | `O`/`R` | Rămâne `O`/`R` |

## 6. Pași

Fiecare pas se livrează separat (`build/eod.ps1`). Pașii de bibliografie și cel de domeniu se încheie cu întrebări pentru Aurelian; regulile nu se schimbă fără răspunsul lui.

| Pas | Ce face | Schimbă conținutul regulilor | Stare |
| --- | --- | --- | --- |
| T0 | Inventarul și acest plan | Nu | Făcut, 15.12.2026 |
| T1 | Fundația: `_SABLON.md`, `SURSE.md` (sursele din propunere, fiecare redeschisă), `CHANGELOG.md` scos din index, `check-docs.ps1` adaptat la blocuri și subfoldere | Nu | Făcut, 15.12.2026: 21 de surse deschise (două adrese corectate), restul `NEVERIFICAT`; verificatorul citește ambele forme de regulă prin `build/DocsRules.psm1`, cu 10 teste Pester; cere la fiecare bloc Nivel, Motiv, Sursă cunoscută și Verificare și limitează fișierele pe subiecte la 150 de linii |
| T2 | `00_Proces`: cele nouă fișiere; `GIT-01`–`GIT-06` și checklist-ul mutate | Nu (conținut nou numai pentru revizuire) | Făcut, 15.12.2026: `GIT_CI.md` și `CHECKLIST_REVIZUIRE.md` au dispărut; regulile `GIT` au textul vechi în câmpul „Detalii”, adăugat șablonului; procedurile de rulare din `GIT_CI.md` și `TESTE.md` sunt în anexa `Verificari_Rulare.md`; trimiterile din `AGENTS.md`, `CLAUDE.md`, instrucțiuni și skill-uri actualizate |
| T3 | `01_SQLServer`: migrarea formei pentru `SQL`, `SP`, `MIG`; fișierele vechi dispar; linkurile și instrucțiunea SQL actualizate | Nu | Făcut, 15.12.2026: 57 de reguli în zece fișiere, cu textul vechi neschimbat în „Detalii” (mutat de un script, nu rescris); `SQL-16` împărțită în `SQL-16a`–`SQL-16d`; `SQL-20` și `SP-13` direct în `05_ERP_Domain` (fișiere în lucru până la T7); motivul, exemplele și verificarea fiecărei reguli sunt scrise de Claude și nu au fost încă validate; toate sursele sunt deocamdată `DECIZIE-PROPRIE` |
| T4 | `01_SQLServer`: confruntarea cu bibliografia (Sommarskog, ghidurile Microsoft, OWASP, DbUp); raport cu confirmări, conflicte, propuneri | Numai ce aprobă Aurelian | Raport făcut, 15.12.2026 ([RAPORT-BIBLIOGRAFIE-SQL.md](RAPORT-BIBLIOGRAFIE-SQL.md)): 9 reguli au primit sursă; 7 diferențe față de surse (B1–B7), 4 abateri ale codului (C1–C4) și 5 reguli propuse (P1–P5) așteaptă decizia lui Aurelian |
| T4a | Corecturile aprobate după T4: `SET XACT_ABORT ON` în cele 867 de proceduri fără el, verificarea în `build/check-sql-scripts.ps1`, `SP-03` rescrisă, abaterea de la `SQL-16c` pentru doi indecși (DS13, DS14, DS16) | Da (`SP-03`, validată) | Făcut, 15.12.2026 |
| T4c | Regulile validate după T4: `SP-26`, `SP-27`, `SP-28`, `SQL-26`, `MIG-08`; verificarea automată a lui `SP-25` (DS17, DS18) | Da (reguli noi, validate) | Făcut, 15.12.2026: 129 de reguli; verificarea `SP-25` a trecut fără nicio corectură (1.273 de proceduri cu `@CompanyId`, 153 cu excepția marcată) |
| T4b | Teste de integrare pentru cele 6 proceduri cu `TRY…CATCH`: ramura cu eroarea prinsă, în tranzacția pipeline-ului, urmată de o scriere; corectură unde defectul e real (DS15) | Nu | Făcut, 15.12.2026: patru proceduri (`fin.usp_PaymentProposal_Save` și cele trei `…_Ensure` de setări) doar traduc sau retrimit eroarea, deci nu au defect; `core.usp_ItemVariant_Ensure` și `core.usp_ItemVariant_Generate` înghițeau eroarea 547 și picau cu 3930 în tranzacția apelantului când varianta implicită era încă referită (test nou, picat înainte de corectură). Corectate: `XACT_ABORT` oprit numai pe durata ștergerii, cu `-- SP-27, exceptie:` |
| T5 | `02_CSharp`: migrare, apoi bibliografie (Fowler, Microsoft, RFC 9457) | La fel | Migrarea făcută, 15.12.2026: 43 de reguli (`NET`, `SEC`, `TST`) în șapte fișiere din `02_CSharp` și trei din `05_ERP_Domain` (`Money_Rounding`, `Localization`, `Fiscal_eFactura_SAFT`), cu textul vechi în „Detalii”; `BACKEND_NET.md`, `SECURITATE.md` și `TESTE.md` au dispărut. Bibliografia făcută, 15.12.2026 ([RAPORT-BIBLIOGRAFIE-CSHARP.md](RAPORT-BIBLIOGRAFIE-CSHARP.md)): cele 4 surse citite integral; 3 reguli au primit sursă; cele 6 diferențe, 2 abateri și 3 propuneri aprobate și aplicate (DS23). **Încheiat** |
| T6 | `03_React` și `04_TypeScript`: migrare, apoi bibliografie (react.dev, TkDodo, typescript-eslint) | La fel | Migrarea făcută, 15.12.2026: 18 reguli `UI` în șase fișiere, `UI-03` împărțită în `UI-03a` și `UI-03b`, `UI-05`, `UI-06` și `UI-08` în `05_ERP_Domain`; `FRONTEND_REACT.md` a dispărut, deci toate cele 124 de reguli sunt în structura nouă. Bibliografia făcută, 15.12.2026 ([RAPORT-BIBLIOGRAFIE-REACT.md](RAPORT-BIBLIOGRAFIE-REACT.md)): cele 3 surse citite integral; 2 reguli au primit sursă; cele 4 diferențe, 2 abateri, forma excepției ESLint și 3 propuneri aprobate și aplicate (DS24). **Încheiat** |
| T7 | `05_ERP_Domain`: hărțile, regulile mutate, candidatele `DE CONFIRMAT` din cod; sursele fiscale de nivel 1 citite efectiv | Numai ce aprobă Aurelian | Făcut, 15.12.2026, fără schimbări de reguli: hărțile `Audit_Trail`, `Document_Numbering` și `Concurrency`; trimiterile la specificații în cele patru fișiere existente; `CF-319`, `OMFP-2634` și `RO-CIUS` deschise și citite (cu limitele din raport). Constatările și candidatele din [raportul domeniului ERP](RAPORT-DOMENIU-ERP.md) au fost aprobate (DS25): `NET-29` și `NET-30` noi, `TST-06` precizată, `UblInvoiceWriter` refuză textele prea lungi, codul trece prin `RomaniaTime` |
| T8 | Rutarea: indexul complet, `AGENTS.md`, instrucțiunile, regulile `.claude`, `.github/README.md`; verificare că regulile globale se încarcă o singură dată | Nu | Făcut, 15.12.2026: scrierea în folderele `00_Proces`–`05_ERP_Domain` e refuzată din `.claude/settings.json` (DS10, probată: instrumentul de editare a fost refuzat); instrucțiunea de documentație spune același lucru pentru ceilalți agenți; `.github/README.md` și indexul descriu structura pe subiecte; `check-docs` verifică acum rutarea (un singur import în `CLAUDE.md`, punți cu o singură trimitere și fără `AGENTS.md`, fiecare fișier de reguli în index, refuzul pentru fiecare folder). `AGENTS.md` nu a fost schimbat |
| T9 | Agentul de revizuire (`.claude/agents/code-reviewer.md`) și `build/prepare-review.ps1`; legătura cu `erp-autonomous` | Nu | Făcut, 15.12.2026: agentul `code-reviewer` (numai `Read`, `Grep`, `Glob`), `build/prepare-review.ps1` (cerința cu `-Init`, `diff.patch`, `verificari.log` cu verificările alese după fișierele atinse, `build/ReviewChecks.psm1` cu teste Pester), trimiterile din `erp-autonomous`, `erp-vertical-slice`, `CLAUDE.md` și `.github/README.md`. Pasul a trecut el însuși prin revizuire: runda 1 `RESPINS` (diacritice stricate în diff, Pester care putea raporta succes fără teste rulate), corectat |
| T10 | Proba cu defecte plantate: o încălcare obligatorie din fiecare arie, o schimbare în afara scopului, o excepție corect marcată; raport cu ce a prins, ce a ratat, ce a semnalat fără temei | Propuneri de formulare, neaplicate | Făcut, 15.12.2026 ([RAPORT-PROBA-REVIZUIRE.md](RAPORT-PROBA-REVIZUIRE.md)): pas de test la agenții de vânzări, cu agentul `code-reviewer` propriu-zis; verificările mecanice au trecut cu toate plantările, agentul le-a prins pe toate șase (runda 1 `RESPINS`, runda 2 `APROBAT`), a acceptat excepția și nu a semnalat nimic fără temei; a ratat tipurile API scrise de mână (`UI-03b`, fără verificare) și a aprobat cu testul de integrare nerulat. Codul de probă a fost anulat. Propunerile F1–F5 aprobate și aplicate (DS26) |
| T11 | Măsurarea `strict-type-checked` și `stylistic-type-checked` (numai numere; DS24), apoi activarea a ce aprobă Aurelian | Nu | Măsurarea făcută, 15.12.2026 ([RAPORT-MASURARE-ESLINT.md](RAPORT-MASURARE-ESLINT.md)): `recommended-type-checked` peste configurarea de azi aduce 151 de abateri în 9 reguli; `strict-type-checked` cu `stylistic-type-checked` aduce 4.655 în 22 de reguli (89% din două reguli de formă), iar lint-ul trece de la 30 s la 1 min 49 s, respectiv 4 min 18 s. Varianta V2 activată (DS27): cele 218 abateri corectate în 106 fișiere, fără nicio dezactivare pe rând; hook-ul de după editare pe `eslint.fast.config.js`; `UI-01` actualizată. **Încheiat** |

## 7. Rămase de făcut

- Din DS28: refuzul scrierii în folderele de reguli a fost suspendat (rândurile comentate în `.claude/settings.json`) și repus de Aurelian pe 22.12.2026 (R77, închis; livrat odată cu pasul TS4). Punctele de mai jos sunt urmărite și în [Rămase generale](../RAMASE-GENERALE.md), secțiunile 1.1 și 3.
- Din G6 (15.12.2026): suita E2E completă a rulat de două ori după T11 (30 din 31, apoi 31 din 31), deci conversiile scoase la T11 sunt acoperite și de E2E (R12 închis); `fixed-assets-m7.spec.ts` a picat o dată la notificarea scanării și e urmărit ca test instabil (R88 din Rămase generale).
- Din T11 (DS27): 41 de conversii `String(...)` pe valori pe care tipurile generate le dau deja ca text au fost scoase (`no-unnecessary-type-conversion`); dacă un câmp vine de la server ca număr, deși `schema.d.ts` spune text, locul nu mai e apărat. Acoperit numai de testele Vitest existente și de tipuri, nu de o rulare E2E.
- **Închis, 16.12.2026 (G10, R83)**: erorile de client (400–499) nu se mai reîncearcă în interogări, deci tabloul de bord al vânzărilor (și orice alt ecran) arată imediat mesajul serverului, nu „Se încarcă…”.
- **Închis, 15.12.2026 (G3, R6)**: toate tipurile scrise de mână din `e2e` au fost comparate cu contractul; niciunul nu mai declară o zecimală ca `number`. Textul inițial: din T11 (revizuire): fișierele din `e2e` citesc răspunsurile cu tipuri scrise de mână (`as { … }` peste `json()`), care pot contrazice contractul; `purchasing-fixture.ts` declara două sume ca `number`, deși vin ca text (corectat). Celelalte nu au fost verificate.
- Din T11 (revizuire): `build/ReviewChecks.psm1` rulează acum și verificarea Prettier (G2, 15.12.2026); testele E2E rămân în afara lui (durata), deci jurnalul revizuirii nu le dovedește; `eslint.config.js` ia acum regulile din `recommendedTypeChecked` după numele configurării (G7, 15.12.2026).
- ~~Din T11: restul regulilor din `strict-type-checked` și `stylistic-type-checked`; durata lint-ului cu V2 pe mașina GitHub și în pre-commit~~ făcut (G47, 17.12.2026): duratele măsurate, 28 de reguli fără abateri activate, restul variantelor V3 și V4 rămân oprite prin hotărârea lui Aurelian ([raportul, secțiunea 6](RAPORT-MASURARE-ESLINT.md)).
- Din revizuirea pasului G5 (15.12.2026): `test-e2e.ps1` lăsa două variabile de mediu setate în sesiunea apelantului (corectat la G7); `check-api.mjs` nu are test automat și nu rulează în `eod.ps1` (R87 din Rămase generale).
- **Închis, 15.12.2026 (G5, R8)**: verificarea automată a regulii `UI-03b` e `npm run check:api` (regenerează contractul de la Host într-un folder temporar și îl compară cu `openapi/erp-api.json` și `schema.d.ts`), rulat de `build/test-e2e.ps1` înaintea testelor. Textul „Verificare” al regulii și anexa de rulare, actualizate la G51 (R86).
- **Închis, 15.12.2026 (pasul G1 din Rămase generale, R1–R3)**. Din T10, găsite de agent în cod neatins de probă (verificate): `sales.usp_SalesAgent_Save` face `UPDATE`-ul și `SELECT`-ul final fără `CompanyId` (`SP-25`; apărat azi de citirea de dinainte); `SalesCustomerIntegrationTests` și `SalesCreditIntegrationTests` calculează `Today` ca `DateTime.UtcNow.AddHours(2)` (`NET-29`, greșit o oră pe zi vara); în `AgentsPage.tsx` numele agentului are `maxLength={100}`, coloana are 150.
- **Închis, 15.12.2026 (G7, R81)**. Din revizuirea pasului G1 (15.12.2026), în afara pasului: câmpul `Today` nefolosit în `SalesCreditIntegrationTests`; o citire a `sales.SalesAgent` fără `CompanyId` în `SalesAnalysisIntegrationTests`; `DateTime.UtcNow` ca moment în `DeliveryLogisticsIntegrationTests` (R81 din Rămase generale).
- **Închis, 24.12.2026 (R72)**. Din T10, neprobate: un defect fără model corect alături, `NET-14`, o migrare, un diff mare, o excepție cu motiv slab (secțiunea 7 a raportului); probate la R188 și R72 (secțiunile 8 și 9).
- Din T9: ~~`build/eod.ps1` judecă Pester după `FailedCount`~~ (închis la G2, 15.12.2026: după rezultatul rulării). ~~`prepare-review.ps1` rulează din nou compilarea și testele pe care le rulează și `eod.ps1`: timpul unui pas cu cod crește cu durata lor~~ (închis la R71, 24.12.2026: repetarea rămâne, e ultima verificare înainte de push).
- **Închis, 15.12.2026 (G2)**: ieșirea cu 2 fără cerință și șablonul scris de `-Init` au teste Pester (`build/tests/PrepareReview.Tests.ps1`).
- Din T8: refuzul din permisiuni acoperă instrumentele de editare ale Claude Code, nu și comenzile din terminal; Copilot nu are echivalent (acolo e numai instrucțiunea). La o revizuire cerută, Aurelian scoate temporar rândul din `.claude/settings.json` sau face el modificarea.
- Din T8: neverificat dacă instrucțiunile pe domenii se încarcă în Claude Code numai la fișierele potrivite (punțile cu `paths`) sau toate la pornire; se vede într-o conversație nouă cu `/memory`, înainte de a deschide vreun fișier.
- Din revizuirea pasului G9 (16.12.2026), în afara pasului: gruparea pe lună din `inv.usp_InventoryCount_Accuracy`, o mențiune rămasă în revizia ecranului ADM-01, două comentarii puse greșit în Worker, întinderea excepției de licență din `NET-29`, exporturile fără test pe dată (R90 din Rămase generale; închis la G51, 17.12.2026).
- Din G8 (15.12.2026): cele 14 proceduri și view-uri care luau „azi” din ceasul UTC sau al serverului iau ziua României în SQL (`AT TIME ZONE N'GTB Standard Time'`), iar `TodaySourceTests` citește și `Programmability`; `SqlServerDay` a dispărut. La G9 (16.12.2026) s-au închis și restul: exporturile din aplicație, anul din ceas în trei proceduri, joburile de noapte mutate în fusul României, numele de fus unificat pe `GTB Standard Time`. Regula pentru „azi” în SQL e în `NET-29` din 17.12.2026 (G51, R89).
- Din T7 (DS25): ~~data UTC folosită ca „azi” nu e prinsă automat~~ (închis la G4, 15.12.2026: testul de arhitectură `TodaySourceTests` citește sursele; textul „Verificare” din `NET-29` actualizat la G51, R84); testul e-Factura cu Schematronul oficial, la pasul de e-Factura din Vânzări; autofactura (tipul 389) de lămurit la specificația Vânzărilor; D406 lunar la schema 2.4.9 e urmărit la Finanțe, punctul 4.3.
- Din T7: necitite sau necomparate: consolidarea din 11.12.2026 a Codului fiscal (portalul a dat eroare), lista mențiunilor obligatorii de la art. 319 alin. (20) față de validatorul și tiparul facturii, artefactele Schematron e-Factura, validatorul DUK pentru D406, OPANAF 1783/2021, OUG 120/2021, Legea contabilității.
- Din T5: regulile `SEC` nu au nicio sursă citită în bibliografie (OWASP are numai pagina de SQL injection). **Închis, 25.12.2026 (R74)**: [raportul bibliografiei de securitate](RAPORT-BIBLIOGRAFIE-SECURITATE.md).
- Din T4b: `core.usp_ItemVariant_Generate` e probată numai prin comandă (`GenerateItemVariants`); ajutorul `Use` din testele Nucleului apelează serviciile fără tranzacție, deci alte ramuri cu eroare ale serviciilor apelate așa nu sunt probate în tranzacție. **Închis, 16.12.2026 (G15, R73)**: `Use` deschide unitatea de lucru și face commit.
- Din T4: Row-Level Security ca a doua plasă și mecanismul de criptare din `SP-20` se discută la documentul 06 Securitate.
- Din T4: anexele lui Sommarskog (servere legate, CLR, Service Broker) sunt necitite: tehnologii nefolosite în proiect. Părțile 1–3 sunt citite integral, iar constatările D1–D6 sunt închise ([raport](RAPORT-BIBLIOGRAFIE-SQL.md), secțiunea 7).
- Din T2: punctul de checklist despre lista „Rămase de făcut” și pasul 9 din `erp-vertical-slice` erau trunchiate din 15.12.2026 (commitul `c7e173a6`, textul de după „iar lista” lipsea); au fost completate după regula din `AGENTS.md`. De confirmat de Aurelian că formularea e cea dorită.
- `Docs/PLAN_Bune_practici.md` (propunerea inițială) rămâne în depozit până când Aurelian spune că se poate șterge.

## 8. Întrebări pentru Aurelian

Î1–Î7 au primit răspuns pe 15.12.2026 (deciziile DS5–DS12).

Î8 (T10) a primit răspuns pe 15.12.2026 (decizia DS26). Î9 (T11) a primit răspuns pe 15.12.2026 (decizia DS27). Niciuna deschisă.
