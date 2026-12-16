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
| DR8 | `NET-25`: toate câmpurile de sume, prețuri și cantități din contractul API trec la text, pe pași (pasul R13); regula rămâne neschimbată. |
| DR9 | `core.usp_TransactionType_Get`: codul 50041 din Nucleu 3.6.5 se păstrează; procedura nu filtrează pe firmă, iar apelanții care iau tranzacția din cerere compară firma (pasul R14). |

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
| R12 | `SP-25`: verificarea celor 157 de proceduri din secțiunea 5; fiecare primește `@CompanyId` sau comentariul de excepție, cu testele de integrare ale modulului | Nu | Făcut, 15.12.2026: 2 proceduri au primit `@CompanyId`, 155 comentariul de excepție (secțiunea 5) |
| R13 | `NET-25` (DR8): câmpurile de sume, prețuri, cantități și cursuri din contractul API trec de la număr JSON la text, câte un modul pe pas (Nucleu, Finanțe, Stocuri, Achiziții, Vânzări, apoi celelalte), fiecare cu tipurile OpenAPI regenerate, interfața adaptată și testele modulului | Nu (DR8) | Făcut, 15.12.2026: mecanismul comun (`DecimalText` în `Erp.Core.Api`: convertor JSON și regulă în schema OpenAPI, pentru orice tip din spațiile de nume `Erp.*`), Nucleul (21 de câmpuri), Stocurile, Integrările, Finanțele, Mijloacele fixe, Achizițiile (435 de câmpuri) și Vânzările (529); valorile se scriu fără zerourile de la coadă ale scalei din bază (`12.5`, nu `12.500000`), cum le arăta și numărul JSON. Lista de module din pașii intermediari a fost înlocuită cu regula generală; contractul a rămas identic |
| R14 | `SP-25`: verificarea pe codul apelant a celor 4 căutări după `Id` rămase din grupa „întorc firma rândului” (secțiunea 5) | Nu | Făcut, 15.12.2026: 2 au primit `@CompanyId`, una a rămas excepție (pas intern); la `core.TransactionType_Get` firma o compară apelanții (DR9) |
| R15 | `UI-05`: verificarea automată a folosirilor greșite ale zecimalelor text în interfață (adunare, comparație, egalitate, test de adevăr între texte), pe care compilatorul nu le refuză | Nu | Făcut, 15.12.2026: `scripts/check-decimal-text.mjs` (`npm run check:decimal`), rulat în `ci-web.yml` și în hook-ul pre-commit; urmărește și variabilele locale inițializate dintr-un câmp zecimal. A găsit încă două locuri în estimarea liniei de comandă de achiziție |

## 4. Rămase de făcut

- După R13 (închis): în contract mai sunt numerice numai șase valori din adresă (`qty`, `netPrice`, `discountPct`, `value`, `widthMm`, `heightMm`), care circulă oricum ca text. În interfață, totalurile se adună exact (`sumAmounts`), dar estimările și afișările (valoarea liniei înainte de salvare, procente, colorarea rândurilor) citesc încă valorile cu `Number`; valoarea salvată o calculează serverul. Compilatorul nu refuză adunarea, comparația și egalitatea între două texte; le prinde `npm run check:decimal` (R15), dar nu și când valoarea trece printr-o funcție sau printr-un obiect nou.
- Contractul OpenAPI din depozit rămăsese în urmă cu 26 de rute față de server (regenerat în R13, pasul Nucleului); de regenerat la fiecare schimbare de API, nu numai la cele de interfață.
- Testele end-to-end (Playwright): rulate la 15.12.2026 după R15, 31 din 31 trecute, după adaptarea lor la zecimalele text (valorile trimise de funcțiile ajutătoare) și la două ecrane schimbate. **Închis, 15.12.2026 (pasul G3 din Rămase generale, R7)**: `sales-pricing.spec.ts` (lista de prețuri BAZA) și `sales-reports.spec.ts` (tabloul de bord) picau rulate singure, fiindcă setările de vânzări ale firmei demonstrative apar abia la prima lor citire; testele le cer acum singure (`ensureSalesSettings`).

## 5. Inventarul `SP-25` (15.12.2026) și rezultatul R12

Din 1.623 de proceduri, 157 ating cel puțin o tabelă cu `CompanyId` fără să aibă parametrul `@CompanyId` (lista e scoasă automat din scripturi, după numele tabelelor din text). R12 le-a trecut pe toate; celelalte proceduri fără parametru (186) nu ating nicio tabelă pe firmă.

**Au primit `@CompanyId` (4):** în R12, `fin.usp_JournalEntry_ControlledAccounts` și `purch.usp_Rfq_HasOrders`, apelate cu `Id` din cerere înaintea oricărei verificări de firmă; în R14, `fin.usp_TreasuryAccount_GetBalance` și `sales.usp_PriceList_Info` (contracte pentru alte module, încă fără consumatori: firma a intrat și în `ITreasuryAccountQueries`, `IPriceListQueries`). Teste de integrare că un `Id` al altei firme se comportă ca inexistent: pentru primele două.

**Au primit comentariul de excepție `-- SP-25, exceptie: ...` (153), pe grupe:**

| Grupă | Număr | Motivul scris în procedură |
| --- | --- | --- |
| Citiri și scrieri după `Id`, cu firma verificată de apelant | 13 | Motivul fiecăreia, cu apelantul care a verificat firma |
| Lucrători de sistem și operații ale instalării (outbox, inbox, email, notificări, joburi, coada ANAF, conturi expirate) | 46 | Prelucrează rândurile tuturor firmelor |
| Unificări de parteneri și articole, consumatori de evenimente | 15 | Nomenclator comun: mută rândurile din toate firmele |
| Ajutătoare interne | 13 | Apelate dintr-o procedură care a filtrat deja pe firmă |
| Nomenclatoare ale instalării (parteneri, articole, roluri, planuri de conturi, modele de contare, nomenclatoarele vânzărilor) și istoricul fișelor | 29 | Tabelele pe firmă sunt citite numai pentru legături sau folosire în orice firmă; la istoric, accesul la fișă îl verifică apelantul |
| Ecrane pe mai multe firme | 13 | Firmele vin din drepturile actorului (`@ActorId`, `core.fn_UserCompanies`) |
| Firma în parametru cu alt nume (`@FromCompanyId`, `@ContextCompanyId`…) | 5 | Operație între firme sau nomenclator comun cu rânduri ale firmei |
| Administrare la nivelul instalării sau al grupului (firme, utilizatori, plan alternativ, balanța de grup) | 15 | Lucrează peste firme prin definiție |
| Căutări după `Id` pentru alte module sau pași interni | 5 | `core.DimensionValue_Get` și `sales.Invoice_Summary` întorc firma rândului, pe care o compară apelantul; `fin.JournalEntry_FirstError` e apelată numai din SQL; `fin.JournalEntry_Header` citește nota abia scrisă în aceeași tranzacție; `core.TransactionType_Get` întoarce și tranzacția altei firme (DR9): cei 9 apelanți care o iau din cerere folosesc `GetForCompanyAsync`, care o refuză cu codul lui 50041; ceilalți o citesc de pe un document deja filtrat pe firmă |

**Adăugate pe 16.12.2026 (pasul G36), semnalate de controlul automat al identificatorilor (4):** `intg.usp_AnafRequest_ETransport` (cu `@Id` o citesc consumatorii și joburile ANAF, care iau firma din rezultat), `fin.usp_AccountMappingRule_Save` (regulile țin de planurile alternative ale instalării; firma e condiția regulii), `fin.usp_AltMappingRequest_RunNext` (pas de job; firma vine din lunile cererii), `core.usp_PropertyDefinition_Save` (administrare la nivelul instalării, ca lista proprietăților; firma e un câmp al definiției).

Regăsire: `Select-String -Path src -Recurse -Include *.sql -Pattern 'SP-25, exceptie'`.
