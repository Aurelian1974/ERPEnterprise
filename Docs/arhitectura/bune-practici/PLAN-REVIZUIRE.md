# Bune practici · Planul revizuirii din 15.12.2026

Plan de lucru pentru revizuirea de formă și concordanță a [Bunelor practici](BUNE_PRACTICI.md) și a configurării agenților (`AGENTS.md`, `CLAUDE.md`, `.github`, `.claude`). Cerut de Aurelian pe 15.12.2026. Nu e o parte cu reguli: se citește numai când se lucrează la această revizuire și se retrage când lista din secțiunea 4 e goală.

## 1. Ce s-a constatat

**Încărcarea regulilor.** Lanțul funcționează (`CLAUDE.md` importă `AGENTS.md`; `.claude/rules/<domeniu>.md` importă instrucțiunea din `.github/instructions`, care trimite la partea din Bune practici), fără linkuri rupte și cu globuri identice. Goluri:

- `SECURITATE.md`, `GIT_CI.md` și checklist-ul pentru cod nu sunt trimise de nicio instrucțiune pe domeniu.
- Regulile SQL se încarcă numai la `**/*.sql`, nu și la SQL-ul scris în C# (store-uri și interogări din `Infrastructure`).
- `backend.instructions.md` și `sql.instructions.md` nu cuprind `NET-22`–`NET-24`, `SP-22`–`SP-24` și precizarea `SQL-16`.
- `AGENTS.md` (778 de cuvinte), `CLAUDE.md` (746) și `erp-autonomous` (514) depășesc limitele din [ghidul de configurare](../../../.github/README.md).
- Agentul ERP Implementer interzicea commitul fără autorizare, contrar permisiunii permanente din `AGENTS.md`.
- Detaliul despre DropDownList din `frontend.instructions.md` nu are regulă-sursă în `UI-12`.
- `erp-vertical-slice` nu pomenește livrarea, checklist-ul și lista „Rămase de făcut”.

**Conținutul părților.**

- `GIT-04`, `TST-03` și `TST-08` amestecă regula, procedura de rulare și istoricul deciziilor într-o singură celulă de 400–1000 de cuvinte.
- Contradicții: „CI la fiecare push” față de verificările locale din 09.12.2026 (`GIT-04`, `MIG-07`, `TST-09`); Setup împărțit „în 5 părți” și „în 3 joburi” (`TST-03`); actualizare lunară (`SEC-04`) față de Dependabot săptămânal (`GIT-04`).
- Lipsesc reguli pentru: izolarea pe `CompanyId` în proceduri și interogări; sumele ca string în JSON pe server; convențiile de API; testele de interfață (Vitest) și Pester; antiforgery, chei API și accesul între firme în `SECURITATE.md`.
- Checklist-ul nu acoperă `NET-06`, `NET-07`, `NET-16`, `UI-05`, `UI-07`, `SEC-03`, `SEC-04`, `GIT-02`, `TST-09` și lista „Rămase de făcut”.
- Antetul indexului era un paragraf de istoric; revizuirile din 03.12 și 15.12 erau nevalidate.

## 2. Decizii (Aurelian, 15.12.2026)

| Nr. | Decizie |
| --- | --- |
| DR1 | Planul stă în acest fișier, cu lista „Rămase de făcut”. |
| DR2 | `AGENTS.md` și `CLAUDE.md` se scurtează sub limită; limita nu se ridică. |
| DR3 | `.editorconfig` se creează, într-un pas propriu. |
| DR4 | Revizuirile din 03.12.2026 și 15.12.2026 sunt validate. |
| DR5 | Regulile `SP-25`, `NET-25`, `NET-26`, `TST-10`, `SEC-06`, `SEC-07` și precizarea la `SEC-04` sunt validate. |
| DR6 | `NET-13`: se activează `AnalysisMode` `Recommended` (pasul R10). |
| DR7 | `UI-01`: Prettier se adaugă în `src/Web/erp-web` (pasul R11). |

## 3. Pași

Fiecare pas se livrează separat cu `build/eod.ps1`. Regulile noi sau cu sens schimbat se trec în tabelul reviziei din index; cele din R1 și R4 au fost validate de Aurelian pe 15.12.2026 (DR5).

| Pas | Ce face | Schimbă conținutul regulilor | Stare |
| --- | --- | --- | --- |
| R1 | Concordanță: `MIG-07`, `TST-09`, `SEC-04`, intervalul `NET` din instrucțiuni, agentul Implementer | Numai `SEC-04` (precizare, validată) | Făcut, 15.12.2026 |
| R3 | Indexul: tabel de stare și istoric, validările DR4, nota despre ordinea ID-urilor | Nu | Făcut, 15.12.2026 (livrat cu R1) |
| R2 | `GIT-04`, `TST-03`, `TST-08`: regula în câteva fraze, secțiuni separate „Cum rulează” și istoricul deciziilor | Nu, doar forma | Făcut, 15.12.2026 |
| R4 | Reguli noi sau precizate: `CompanyId`, JSON zecimal pe server, convenții de API, DropDownList în `UI-12`, teste de interfață și Pester, completări `SEC` | Da, validate (DR5) | Făcut, 15.12.2026: `SP-25`, `NET-25`, `NET-26`, `TST-10`, `SEC-06`, `SEC-07`, precizarea `UI-12` |
| R5 | Checklist-ul completat cu regulile obligatorii fără punct de verificare | Nu | Făcut, 15.12.2026 |
| R6 | `.github` și `.claude`: trimiteri la `SECURITATE`, `GIT_CI` și checklist; glob pentru SQL din C#; regulile noi în instrucțiuni; `erp-vertical-slice` completat; `AGENTS.md`, `CLAUDE.md` și `erp-autonomous` sub limită | Nu | Făcut, 15.12.2026 (`AGENTS.md` 627 de cuvinte, `CLAUDE.md` 647, `erp-autonomous` 496) |
| R7 | Verificare automată în pre-commit (`build/check-docs.ps1`): linkuri, intervalele de ID-uri din index față de regulile definite, limitele de cuvinte, paritatea `applyTo` ↔ `paths` | Nu | Făcut, 15.12.2026 |
| R8 | `.editorconfig` comun (`NET-13`, DR3), cu avertismentele de compilare pe care le scoate | Nu | Făcut, 15.12.2026: descrie stilul existent, fără severități ridicate; compilarea Release trece cu 0 avertismente |
| R9 | Scanarea dependențelor vulnerabile la livrare (`dotnet list package --vulnerable`, `npm audit`), cerută de `SEC-04` și de vechiul `GIT-04`, dar nerulată nicăieri (constatat la R2) | Nu | Făcut, 15.12.2026: `build/check-vulnerabilities.ps1` în `eod.ps1`, `npm audit` în `ci-web.yml`; prima rulare a găsit și a reparat o vulnerabilitate critică npm (`cross-spawn`); NuGet nu avea niciuna |
| R10 | `AnalysisMode` `Recommended` în `Directory.Build.props` (`NET-13`, DR6): regulile de denumire și de jurnalizare care contrazic convențiile proiectului se dezactivează în `.editorconfig`, cu motiv; restul avertismentelor se repară | Nu | Făcut, 15.12.2026: din 2.270 de avertismente, 13 reguli dezactivate cu motiv (denumiri, jurnalizare, micro-optimizări; în teste și cultura și `Dispose`), 35 de locuri reparate (`CancellationToken` în pipeline, cultura invariantă, opțiuni JSON refolosite), 3 suprimări locale cu justificare |
| R11 | Prettier în `src/Web/erp-web` (`UI-01`, DR7): configurare, script, verificare în `ci-web.yml` și în pre-commit | Nu | Făcut, 15.12.2026: 517 fișiere reformatate într-un commit mecanic, trecut în `.git-blame-ignore-revs` |
| R12 | `SP-25`: verificarea celor 157 de proceduri din secțiunea 5; fiecare primește `@CompanyId` sau comentariul de excepție, cu testele de integrare ale modulului | Nu | De făcut |

## 4. Rămase de făcut

- R12 (tabelul de mai sus), pe lista din secțiunea 5.
- **Decizie cerută (Aurelian), `NET-25`:** contractul OpenAPI are circa 800 de câmpuri de sume, prețuri și cantități ca număr JSON (`qty`, `unitPrice`, `netAmountRon`, `vatAmount`…) și circa 260 ca text, deși `NET-25` și `UI-05` cer text. De hotărât: trecerea tuturor la text (schimbare de contract în toate modulele și în interfață, pe pași) sau schimbarea regulii (numărul JSON permis, cu limita de precizie a tipului `number` din JavaScript, circa 15 cifre semnificative). Până la decizie, câmpurile noi se declară text.

## 5. Inventarul `SP-25` (15.12.2026)

Din 1.611 proceduri, 343 nu au parametrul `@CompanyId`; 157 dintre ele ating cel puțin o tabelă cu `CompanyId` (247 din 582 de tabele). Lista e scoasă automat din scripturi (numele tabelelor apar în textul procedurii), deci e o listă de verificat, nu de greșeli: multe sunt ajutătoare apelate după o citire deja filtrată pe firmă, lucrători de sistem (outbox, coada ANAF, curățări) sau unificări care lucrează declarat pe toate firmele. Pasul R12 le trece pe rând: fie primesc `@CompanyId`, fie primesc comentariul cerut de `SP-25` pentru excepție.

**Fără nicio mențiune `CompanyId` în text (90), clasificate după antetul și parametrii fiecăreia (15.12.2026):**

| Grupă | Proceduri | Ce face R12 |
| --- | --- | --- |
| De verificat pe codul apelant (15): citesc sau scriu după `Id` un document al unei firme | `core.DocumentLine_Reopen`; `fin.BankStatement_PreviousClosing`, `ExpenseReport_SetSettlement`, `JournalEntry_ControlledAccounts`, `OpenItem_FindBySource`, `TaxObligation_Refresh`; `fa.AssetDisposal_Effects`; `intg.AnafConnection_List`; `inv.Depot_ProposeWarehouse`, `Reservation_Uncover`; `purch.CustomsDeclaration_IsConsumed`, `CustomsDeclaration_SetStatus`, `LandedCost_SetValidated`, `Rfq_HasOrders`; `sales.PriceList_Export` | Dacă apelantul nu a verificat deja firma documentului, procedura primește `@CompanyId`; altfel comentariul de excepție |
| Lucrători de sistem, pe toate firmele (24): outbox, inbox, retenții, email, notificări, joburi, coada ANAF | `core.Attachment_PurgeReportSchedule`, `EmailMessage_SetResult`, `ImportJob_Update`, `InboxProcessed_Purge`, `Notification_Digest*`, `Notification_Purge`, `Outbox_*`, `ReportSchedule_Complete`; `fin.AltMappingRequest_Fail`, `TaxReturnGeneration_Update`; `intg.AnafMessage_Set*`, `AnafRequest_*` | Comentariul de excepție cerut de `SP-25` |
| Unificări și consumatori de evenimente, pe toate firmele (10) | `core.Item_Merge`, `Partner_Merge`; `fa.Partner_Merge`; `inv.Item_MergeCheck`; `purch.Item_Merge`, `PurchaseNeedLine_PostponeInactive`, `SupplierInvoice_SetPaid`, `SupplierItem_DeactivateForPartner`, `SupplierPriceList_DeactivateForPartner`; `sales.Item_Merge` | Comentariul de excepție |
| Ajutătoare interne, apelate dintr-o procedură care a filtrat deja pe firmă (13) | `core.DocumentLink_Available`, `DocumentLink_EnsureSourceFree`, `DocumentLink_SetState`; `fin.CashAdvance_Apply`, `CashAdvance_RefreshStatus`, `OpenItemSchedule_Refresh`; `fa.AssetOperation_Check`; `purch.ImportReceipt_RefreshCosts`, `ImportReceipt_SaveCosts`, `PurchaseNeed_RefreshOpen`, `PurchaseOrder_ApplyVersion`, `Rfq_RefreshStatus` | Comentariul de excepție, cu procedura apelantă |
| Nomenclatoare ale instalării, care ating numai în treacăt o tabelă pe firmă (28): parteneri, articole, utilizatori, roluri, planuri de conturi, modele de contare, nomenclatoarele vânzărilor | `core.DimensionType_Save`, `Employee_History`, `Item_Get`, `Item_History`, `Item_Save`, `Partner_Get`, `Partner_History`, `Partner_Save`, `Role_Delete`, `User_GetAccount`, `User_History`; `fin.AccountMappingRule_Reorder`, `AltGlAccount_Save`, `AltMapping_Check`, `ChartOfAccounts_List`, `GlAccount_DimensionRules`, `GlAccount_RefreshPostable`, `IntercompanyPair_Save`, `PostingModel*`; `sales.PriceRoundingRule_*`, `SalesNomenclature_*` | Nimic, dacă verificarea confirmă că datele întoarse nu sunt ale unei firme anume; istoricul (`*_History`) se verifică pe scope-ul auditului |

**Cu `CompanyId` folosit în text, dar fără parametru (67), de obicei firma dedusă din rândul citit:**

- `core` (28): `Attachment_Copy`, `Audit_Get`, `Audit_Search`, `Company_Get`, `Company_History`, `Company_Save`, `DimensionValue_Get`, `EmailMessage_Get`, `Employee_Get`, `EmployeeLookups_Get`, `LoginEvent_Insert`, `OrgTree_Get`, `Outbox_FetchBatch`, `Outbox_Get`, `Outbox_Retry`, `Outbox_Search`, `Outbox_Summary`, `PropertyDefinition_List`, `ReportSchedule_Due`, `TransactionType_Get`, `User_CreateInitialAdmin`, `User_DeactivateExpired`, `User_EmergencyReset`, `User_EnsureManageable`, `User_Get`, `User_Save`, `UserLookups_Get`, `UserRoleAssignment_Save`
- `fin` (26): `AccountMappingRule_List`, `AltChart_Get`, `AltChart_Save`, `AltMapping_Months`, `AltMappingRequest_List`, `BankFolderImport_Accounts`, `CashAdvance_MarkOverdue`, `CashFlow_Companies`, `CashRegisterDay_ListAutoClose`, `FiscalYear_DueForCreation`, `GlAccount_SetActive`, `GlAccountDimensionRule_Save`, `GroupBalance_Get`, `GroupBalance_Run`, `Intercompany_DifferenceDocuments`, `Intercompany_Differences`, `JournalEntry_FirstError`, `JournalEntry_Header`, `Partner_Merge`, `PartnerPaymentBehavior_Companies`, `PostingModel_Create`, `RecurringEntryTemplate_Companies`, `Report_CompanyDimensions`, `TaxCalendar_Group`, `TaxReturnGeneration_Next`, `TreasuryAccount_GetBalance`
- `intg` (5): `AnafCompany_List`, `AnafConnection_Due`, `AnafMessage_Undownloaded`, `AnafRequest_Claim`, `AnafRequest_Get`
- `inv` (3): `Item_Merge`, `ItemStockSettings_EnsureDefaults`, `Partner_Merge`
- `purch` (2): `Partner_Merge`, `PurchaseApproval_UserDeactivated`
- `sales` (3): `Invoice_Summary`, `Partner_Merge`, `PriceList_Info`
