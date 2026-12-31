# ERP · Bune practici (SQL și cod)

14 noiembrie 2026 · Aurelian · **Validat**; starea fiecărei completări e în [Stare și istoric](#stare-și-istoric). · Versiune editabilă (anterioară împărțirii): https://claude.ai/artifact/JP7yeX8cA7AP8PRRMJGiTA

Acest document strânge regulile de scriere pentru tot codul ERP-ului: baza de date SQL Server, backend-ul .NET, frontend-ul React, testele și fluxul de lucru Git. E un document transversal: nu aparține unei secțiuni, ci se aplică tuturor. Pornește de la principiile P1–P10 din [01 Scop și principii](../01-scop-si-principii/SCOP_SI_PRINCIPII.md) și de la deciziile deja luate: Dapper și proceduri stocate fără ORM, SQL Server 2022, .NET 10, modular monolith, o bază de date per grup de client.

## Părțile documentului

Regulile sunt împărțite pe subiecte, în fișiere de cel mult 150 de linii, în folderele `00_Proces`–`05_ERP_Domain`. **Se citește doar fișierul atins de lucrare**, nu toate; o regulă se găsește căutând `## <ID>`. Agenții nu scriu în aceste fișiere decât la o revizuire cerută ([limitele agenților](00_Proces/AgentBoundaries.md), decizia DS10).

| Parte | Prefix | Conține | Se citește când lucrezi la |
| --- | --- | --- | --- |
| [SQL: schemă și date](01_SQLServer/DatabaseDesign.md) | `SQL-01`–`SQL-26` | [Denumiri](01_SQLServer/Naming.md), [tipuri de date](01_SQLServer/DataTypes.md), [chei, constrângeri și audit](01_SQLServer/DatabaseDesign.md), [indecși](01_SQLServer/IndexingStandard.md), [collation case sensitive](01_SQLServer/Collation.md); `SQL-20` e în [documente validate](05_ERP_Domain/Posting_Immutability.md) | Tabele, coloane, indecși, orice SQL cu denumiri sau text |
| [SQL: proceduri stocate](01_SQLServer/StoredProcedures.md) | `SP-01`–`SP-29` | [Proceduri și șablonul de procedură](01_SQLServer/StoredProcedures.md), [scrierea interogărilor](01_SQLServer/TSQLCoding.md), [tranzacții, concurență, erori și **plajele de coduri de eroare**](01_SQLServer/Transactions_ErrorHandling.md), [securitatea bazei](01_SQLServer/Security.md); `SP-13` e în [bani și rotunjiri](05_ERP_Domain/Money_Rounding.md) | Proceduri, funcții, vederi, SQL din C#, `THROW` |
| [SQL: migrații DbUp](01_SQLServer/Migrations.md) | `MIG-01`–`MIG-08` | Locul și numele scripturilor, obiecte programabile, date livrate, compatibilitate | Scripturi din `Database/Migrations`, `Programmability`, `Seed` |
| [Backend .NET](02_CSharp/Architecture.md) | `NET-01`–`NET-30` | [Structură, contracte și exemplul complet](02_CSharp/Architecture.md), [endpoint-uri](02_CSharp/Api_Endpoints.md), [acces la date](02_CSharp/DataAccess.md), [erori și jurnale](02_CSharp/ErrorHandling_Logging.md), [cod asincron](02_CSharp/Async.md); `NET-17` și `NET-23` sunt în [securitate](02_CSharp/Security.md), `NET-14` și `NET-25` în [bani și rotunjiri](05_ERP_Domain/Money_Rounding.md), `NET-15`, `NET-19`, `NET-21` și `NET-29` în [timp, limbă și comparații](05_ERP_Domain/Localization.md), `NET-30` în [fiscal](05_ERP_Domain/Fiscal_eFactura_SAFT.md) | C#, proiecte .NET, contracte, endpoint-uri |
| [Frontend React](03_React/Components.md) | `UI-01`–`UI-21` | [Structură și componente](03_React/Components.md), [date de pe server](03_React/State_DataFetching.md), [formulare, salvare, permisiuni](03_React/Forms_Validation.md), [temă vizuală](03_React/UI_DesignSystem.md), [TypeScript](04_TypeScript/Types.md) și [contractul API](04_TypeScript/ApiContracts.md); `UI-05` e în [bani și rotunjiri](05_ERP_Domain/Money_Rounding.md), `UI-06` în [timp, limbă și comparații](05_ERP_Domain/Localization.md), `UI-08` în [documente validate](05_ERP_Domain/Posting_Immutability.md) | TypeScript, React, CSS, Razor |
| [Teste](02_CSharp/Testing.md) | `TST-01`–`TST-10` | Tipuri de teste, SQL real, collation la integrare; `TST-06` e în [fiscal](05_ERP_Domain/Fiscal_eFactura_SAFT.md); serverele și rularea în [anexă](00_Proces/Verificari_Rulare.md) | Scrierea și rularea testelor |
| [Git și livrare](00_Proces/Git_Livrare.md) | `GIT-01`–`GIT-06` | Ramuri, mesaje de commit, revizuire, CI, versiuni, kit; rularea scripturilor e în [anexă](00_Proces/Verificari_Rulare.md) | Commit, pull request, workflow-uri, livrare |
| [Securitate și GDPR](02_CSharp/Security.md) | `SEC-01`–`SEC-07` | Intrări nesigure, secrete, date personale, dependențe, fișiere încărcate | Importuri, încărcări, date personale, dependențe |
| [Domeniul ERP](05_ERP_Domain/Money_Rounding.md) | — | Regulile de domeniu, definite în intervalele de mai sus: [bani și rotunjiri](05_ERP_Domain/Money_Rounding.md), [timp, limbă și comparații](05_ERP_Domain/Localization.md), [documente validate](05_ERP_Domain/Posting_Immutability.md), [fiscal](05_ERP_Domain/Fiscal_eFactura_SAFT.md); hărți fără reguli proprii: [audit](05_ERP_Domain/Audit_Trail.md), [numerotare](05_ERP_Domain/Document_Numbering.md), [concurență](05_ERP_Domain/Concurrency.md) | Sume, date, documente validate, fișiere fiscale, numerotare, audit, concurență |
| [Când e gata o schimbare](00_Proces/DefinitionOfDone.md) | — | Checklist-ul de revizuire: verificările pentru o schimbare de cod și pentru un document de arhitectură | Încheierea unui pas, revizuire (`GIT-03`), validarea unui document |
| [Proces](00_Proces/CodeReview.md) | — | [Cerința unui pas](00_Proces/StepDefinition.md), [revizuirea](00_Proces/CodeReview.md) cu [severități](00_Proces/ReviewSeverity.md) și [raport](00_Proces/ReviewReport.md), [excepțiile](00_Proces/Exceptii.md), [limitele agenților](00_Proces/AgentBoundaries.md) | Începerea și revizuirea unui pas cu cod; marcarea unei abateri |

Tabelele revizuirilor (ce s-a schimbat la fiecare regulă și de ce) sunt în [jurnalul modificărilor](CHANGELOG.md); bibliografia verificată, în [surse](SURSE.md); forma unei reguli în fișierele pe subiecte, în [șablon](_SABLON.md).

[Planul revizuirii din 15.12.2026](PLAN-REVIZUIRE.md) nu e o parte cu reguli: se citește numai când se lucrează la revizuire. La fel [planul restructurării standardelor](PLAN-STANDARDE.md), cu [raportul bibliografiei SQL](RAPORT-BIBLIOGRAFIE-SQL.md), [raportul bibliografiei C#](RAPORT-BIBLIOGRAFIE-CSHARP.md), [raportul bibliografiei React](RAPORT-BIBLIOGRAFIE-REACT.md), [raportul bibliografiei de securitate](RAPORT-BIBLIOGRAFIE-SECURITATE.md), [raportul domeniului ERP](RAPORT-DOMENIU-ERP.md), [raportul probei cu defecte plantate](RAPORT-PROBA-REVIZUIRE.md) și [măsurarea regulilor ESLint cu tipuri](RAPORT-MASURARE-ESLINT.md) (trecerea la fișiere pe subiecte, bibliografia și revizuirea de către agent).

## Stare și istoric

| Dată | Ce s-a adăugat sau schimbat | Stare |
| --- | --- | --- |
| 14.11.2026 | Documentul inițial; regulile pentru baza case sensitive (`SQL-21`–`SQL-25`, `NET-21`, `TST-09`) | Validat de Aurelian, 14.11.2026 |
| 20.11.2026 | Tema vizuală (`UI-13`–`UI-17`), garda modificărilor nesalvate (`UI-18`), precizări la `MIG-02` și `MIG-04` despre versionarea automată a scripturilor | Validat de Aurelian, 20.11.2026 |
| 03.12.2026 | Împărțirea pe părți și [revizuirea din 03.12.2026](CHANGELOG.md#revizuirea-din-03122026) (Claude) | Validat de Aurelian, 15.12.2026 |
| 15.12.2026 | [Revizuirea din 15.12.2026](CHANGELOG.md#revizuirea-din-15122026) (Claude): `NET-22`–`NET-24`, `SP-22`–`SP-24`, `SQL-16`, `MIG-04` | Validat de Aurelian, 15.12.2026 |
| 15.12.2026 | [Revizuirea de formă și concordanță](CHANGELOG.md#revizuirea-de-formă-și-concordanță-din-15122026) (Claude), după [plan](PLAN-REVIZUIRE.md) | Regulile noi și precizările (`SP-25`, `NET-25`, `NET-26`, `TST-10`, `SEC-04`, `SEC-06`, `SEC-07`) validate de Aurelian, 15.12.2026; lucrul rămas e în plan |
| 15.12.2026 | Restructurarea pe subiecte, după [plan](PLAN-STANDARDE.md): fundația (pasul T1: [șablonul regulii](_SABLON.md), [sursele](SURSE.md), [jurnalul modificărilor](CHANGELOG.md)); interfață (pasul T6, prima parte: folderele `03_React` și `04_TypeScript`, cu `UI-03` împărțită în două; din acest pas toate cele 124 de reguli sunt în fișiere pe subiecte); backend, securitate și teste (pasul T5, prima parte: folderul `02_CSharp` și trei fișiere din `05_ERP_Domain`, cu textul regulilor neschimbat); SQL (pasul T3: folderul `01_SQLServer`, zece fișiere în locul celor trei părți, cu textul regulilor neschimbat și `SQL-16` împărțită în patru); procesul (pasul T2: folderul `00_Proces`, cu `GIT-01`–`GIT-06` și checklist-ul mutate și cu revizuirea de către agent, propusă); textul regulilor a rămas neschimbat la mutare | În lucru |
| 15.12.2026 | [Modificări după bibliografia SQL](CHANGELOG.md#modificări-după-bibliografia-sql-din-15122026) (Claude): `SP-03` rescrisă, `SP-02`, `SP-25` și `SP-26` verificate automat, reguli noi `SP-26`–`SP-28`, `SQL-26`, `MIG-08`; precizări la `SP-02`, `SP-03`, `SP-27` după lectura integrală a lui Sommarskog | Validat de Aurelian, 15.12.2026 |
| 15.12.2026 | [Modificări după bibliografia C#](CHANGELOG.md#modificări-după-bibliografia-c-din-15122026) (Claude): surse la `NET-16`, `NET-10`, `TST-02`; `NET-10` aliniată la RFC 9457; `TST-07` rescrisă; `NET-15` verificată automat; regulile noi `NET-27`, `NET-28` | Validat de Aurelian, 15.12.2026 |
| 15.12.2026 | [Modificări după bibliografia React](CHANGELOG.md#modificări-după-bibliografia-react-din-15122026) (Claude): surse la `UI-03a` și `UI-01`; forma excepției ESLint, verificată automat; listele de căutare prin `useQuery`; regulile noi `UI-19`–`UI-21` | Validat de Aurelian, 15.12.2026 |
| 15.12.2026 | [Domeniul ERP și sursele fiscale](CHANGELOG.md#domeniul-erp-și-sursele-fiscale-din-15122026) (Claude): hărțile de audit, numerotare și concurență; `TST-06` precizată pentru e-Factura; regulile noi `NET-29`, `NET-30` | Validat de Aurelian, 15.12.2026 |
| 15.12.2026 | [Modificări după proba revizuirii](CHANGELOG.md#modificări-după-proba-revizuirii-din-15122026) (Claude): criteriile cu test de integrare și secțiunile noi ale raportului de revizuire, severitățile confirmate, limita verificării la `UI-03b` | Validat de Aurelian, 15.12.2026 (decizia DS26) |
| 15.12.2026 | [Regulile ESLint cu informații de tip](CHANGELOG.md#regulile-eslint-cu-informații-de-tip-din-15122026) (Claude): `UI-01` descrie configurarea cu `recommended-type-checked` și hook-ul fără tipuri | Validat de Aurelian, 15.12.2026 (decizia DS27) |
| 16.12.2026 | [Precizarea la `SP-25`](CHANGELOG.md#precizarea-la-sp-25-din-16122026) (Claude): ce se poate filtra numai după `Id` după verificarea inițială pe firmă; controlul automat al identificatorilor primiți ca parametru | Validat de Aurelian, 16.12.2026 |
| 17.12.2026 | [Regulile ESLint fără abateri](CHANGELOG.md#regulile-eslint-fără-abateri-din-17122026) (Claude): `UI-01` cuprinde și cele 28 de reguli fără abateri din `strict-type-checked` și `stylistic-type-checked` | Validat de Aurelian, 17.12.2026 |
| 17.12.2026 | [Testele end-to-end](CHANGELOG.md#testele-end-to-end-din-17122026) (Claude): `TST-08` cere test la un flux de ecran schimbat sau la un ecran nou și suita completă înainte de kit | Hotărât de Aurelian, 17.12.2026 |
| 17.12.2026 | [„Azi” în SQL și contractul API](CHANGELOG.md#azi-în-sql-și-contractul-api-din-17122026) (Claude): `NET-29` acoperă calculul în SQL și toate locurile licenței, cu verificarea lui automată; `UI-03b` numește `check:api` | Acceptat de Aurelian, 17.12.2026 |
| 17.12.2026 | [Răspunsul 400 în contractul API](CHANGELOG.md#răspunsul-400-în-contractul-api-din-17122026) (Claude): `NET-10` cere 400 declarat la orice operație cu parametri sau corp, adăugat central; `UI-03b` spune ce prinde fiecare verificare | Hotărât de Aurelian, 17.12.2026 |
| 18.12.2026 | [Revizuirea pe specialiști](CHANGELOG.md#revizuirea-pe-specialiști-din-18122026) (Claude): [revizuirea unui pas](00_Proces/CodeReview.md) pornește întâi specialiștii SQL, C# și UI, în paralel, apoi `code-reviewer`, care verifică constatările lor și dă singurul verdict | Hotărât de Aurelian, 18.12.2026 |
| 21.12.2026 | [Ajutoarele comune pentru accesul la date](CHANGELOG.md#ajutoarele-comune-pentru-accesul-la-date-din-21122026) (Claude): `NET-07` cere `session.Proc`/`session.Sql`, `NET-08` numește ajutorul `Tvp`, amândouă verificate automat pe modulele migrate; `DateOnly` direct prin Dapper (pasul DA6); DTO-ul citit direct (`NET-07`, pasul DA7) și ajutorul comun `TextDecimal` (`NET-25`, pașii DA8 și DA9), completate pe 22.12.2026 | Cerut de Aurelian, 21.12.2026 |
| 22.12.2026 | [Precizările revizuirii unui pas](CHANGELOG.md#precizările-revizuirii-unui-pas-din-22122026) (Claude, cu textele date de Aurelian): pachetul verificat întâi, diff-ul citit integral, runda 1 păstrată, verdictul legat de fișierele revizuite (`prepare-review.ps1 -Verifica`), liste de defecte pentru specialiști | Texte date de Aurelian, 22.12.2026; proba cu defecte plantate de repetat înaintea următorului pas cu cod |
| 23.12.2026 | [Cifrele explicate în antetul obiectelor SQL](CHANGELOG.md#cifrele-explicate-în-antetul-obiectelor-sql-din-23122026) (Claude): regula nouă `SP-29` | Validat de Aurelian, 23.12.2026 |
| 24.12.2026 | [Excepțiile regulii SQL-16c](CHANGELOG.md#excepțiile-regulii-sql-16c-din-24122026) (Claude): tabelele cu `CompanyId` NULL și indecșii care servesc numai o cheie străină; abaterile unificării partenerilor (DS16, DS19) retrase; verificare automată pentru partener și articol | Hotărât de Aurelian, 24.12.2026 |
| 24.12.2026 | [Verificarea regulii NET-22](CHANGELOG.md#verificarea-regulii-net-22-din-24122026) (Claude): cererea tranzacției în consumatori e verificată automat de `ConsumerTransactionTests` | Validat de Aurelian, 24.12.2026 |
| 24.12.2026 | [Verificarea regulii NET-14 și starea excepțiilor](CHANGELOG.md#verificarea-regulii-net-14-și-starea-excepțiilor-din-24122026) (Claude): rotunjirile directe sunt verificate automat de `RoundingTests`; cifrele din `Exceptii.md` aduse la zi | Validat de Aurelian, 24.12.2026 |
| 24.12.2026 | [Semnul % în mesajele THROW](CHANGELOG.md#semnul--în-mesajele-throw-din-24122026) (Claude): `SP-04` cere `%%` în mesajele fixe și `core.fn_ThrowMessage` la cele variabile | Validat de Aurelian, 24.12.2026 |
| 24.12.2026 | [Ordinea livrării](CHANGELOG.md#ordinea-livrării-din-24122026) (Claude): commit local, apoi `build/eod.ps1`, care verifică și face push pe `main` | Validat de Aurelian, 24.12.2026 |
| 25.12.2026 | [Sursele regulilor de securitate](CHANGELOG.md#sursele-regulilor-de-securitate-din-25122026) (Claude): surse la `SEC-01`–`SEC-07`; `SEC-01` cere refuzul DTD-ului, `SEC-05` cere limita și după dezarhivare | Validat de Aurelian, 25.12.2026 |
| 28.12.2026 | [Rundele revizuirii și testele](CHANGELOG.md#rundele-revizuirii-și-testele-din-28122026) (Claude): o corecție înaintea verdictului încheie runda; un flux nou de ecran cere scenariu Playwright; testul care depinde de ziua rulării e constatare | Hotărât de Aurelian, 27.12.2026 |
| 28.12.2026 | [Excepția regulii SQL-16a](CHANGELOG.md#excepția-regulii-sql-16a-din-28122026) (Claude): cheile spre nomenclatoarele care nu se șterg nu cer index; verificare automată | Hotărât de Aurelian, 27.12.2026 |
| 28.12.2026 | [Verificarea regulii SEC-02](CHANGELOG.md#verificarea-regulii-sec-02-din-28122026) (Claude): secretele din Git sunt căutate automat de `build/check-secrets.ps1` | Validat de Aurelian, 28.12.2026 |
| 31.12.2026 | [Părțile integrării SQL](CHANGELOG.md#părțile-integrării-sql-din-31122026) (Claude): `Purchasing` rulează în 5 părți, cum le împarte `build/test-sql.ps1` | Validat de Aurelian, 31.12.2026 |

## Cum se aplică

**Fiecare regulă are un identificator** (de exemplu `SQL-07`, `NET-12`, `UI-03`, `TST-04`), ca documentele de arhitectură, revizuirile de cod și mesajele de commit să o poată referi scurt. Prefixul spune partea în care se găsește (tabelul de mai sus). În fiecare parte regulile sunt grupate pe teme, deci numerele nu sunt neapărat în ordine: o regulă se caută după identificator, nu după poziție. În fișierele pe subiecte (toate ariile, din 15.12.2026) fiecare regulă e un bloc cu titlul `## <ID> — <enunț>` ([șablon](_SABLON.md)), deci se găsește căutând `## SQL-07`; o regulă împărțită are litere (`SQL-16a`–`SQL-16d`, `UI-03a`–`UI-03b`), iar trimiterea la `SQL-16` le cuprinde pe toate.

**Două niveluri**, marcate în tabele cu **O** sau **R**:

- **Obligatoriu (O)**: se respectă întotdeauna. O abatere se acceptă doar scrisă, cu motiv, în documentul modulului (vezi mai jos).
- **Recomandat (R)**: implicit se respectă; se poate ignora când există un motiv bun, fără să fie nevoie de justificare scrisă.

**Cum ține cont de el fiecare document de arhitectură:**

1. Documentele detaliate (02.01–02.15 și secțiunile 03–10) nu repetă aceste reguli; le referă prin identificator acolo unde contează (de exemplu: „schema respectă `SQL-01`–`SQL-20`”).
2. Exemplele de cod și SQL din documente respectă regulile; un exemplu care nu le respectă e o greșeală de corectat.
3. Orice abatere apare în documentul modulului, în secțiunea 7 (Schema SQL) sau 6 (Contracte), într-un rând „Abatere de la `SQL-xx`: ce, de ce, până când” (sau „Permanentă”). Abaterile din cod se marchează ca [excepții](00_Proces/Exceptii.md).
4. La validarea fiecărui document se verifică și conformitatea cu Bune practici ([checklist](00_Proces/DefinitionOfDone.md#3-pentru-fiecare-document-de-arhitectură)).
5. Regulile se modifică doar prin revizuire; o regulă nouă primește următorul număr liber al prefixului, în partea lui, iar o regulă retrasă își păstrează numărul, marcat „retrasă”, ca referințele vechi să rămână corecte. O parte nouă se adaugă în tabelul de mai sus.

## Corespondența cu secțiunile vechi

Documentele scrise înainte de 03.12.2026 trimit la secțiunile documentului unic. Identificatorii regulilor nu s-au schimbat; secțiunile se găsesc astfel:

| Secțiune veche | Acum |
| --- | --- |
| 1 Cum se aplică | [Cum se aplică](#cum-se-aplică) (acest fișier) |
| 2.1–2.4 Schemă, tipuri, chei, collation | Fostul `SQL_SCHEMA.md`: [Naming](01_SQLServer/Naming.md), [DataTypes](01_SQLServer/DataTypes.md), [DatabaseDesign](01_SQLServer/DatabaseDesign.md) și [IndexingStandard](01_SQLServer/IndexingStandard.md), [Collation](01_SQLServer/Collation.md) |
| 3.1–3.3 Proceduri, tranzacții, securitate | Fostul `SQL_PROCEDURI.md`: [StoredProcedures](01_SQLServer/StoredProcedures.md) și [TSQLCoding](01_SQLServer/TSQLCoding.md), [Transactions_ErrorHandling](01_SQLServer/Transactions_ErrorHandling.md), [Security](01_SQLServer/Security.md) |
| 3.4 Migrații DbUp | [Migrations](01_SQLServer/Migrations.md) (fostul `SQL_MIGRATII.md`) |
| 3.5 Șablon de procedură | [StoredProcedures](01_SQLServer/StoredProcedures.md#șablon-de-procedură) (fostul `SQL_PROCEDURI.md`, secțiunea 4) |
| 4.1–4.4 Backend .NET | Fostul `BACKEND_NET.md`: [Architecture](02_CSharp/Architecture.md), [DataAccess](02_CSharp/DataAccess.md), [ErrorHandling_Logging](02_CSharp/ErrorHandling_Logging.md) și [Api_Endpoints](02_CSharp/Api_Endpoints.md), [Async](02_CSharp/Async.md) |
| 4.5 Exemplu de caz de utilizare | [Architecture](02_CSharp/Architecture.md#exemplu-de-caz-de-utilizare-complet) (fostul `BACKEND_NET.md`, secțiunea 5) |
| 5 Frontend | Fostul `FRONTEND_REACT.md`: [Components](03_React/Components.md), [State_DataFetching](03_React/State_DataFetching.md), [Forms_Validation](03_React/Forms_Validation.md), [UI_DesignSystem](03_React/UI_DesignSystem.md), [Types](04_TypeScript/Types.md), [ApiContracts](04_TypeScript/ApiContracts.md) |
| 6 Teste | [Testing](02_CSharp/Testing.md) (fostul `TESTE.md`) |
| 7.1 Git și revizuire | [00_Proces/Git_Livrare.md](00_Proces/Git_Livrare.md) (fostul `GIT_CI.md`) |
| 7.2 Securitate și GDPR | [Security](02_CSharp/Security.md) (fostul `SECURITATE.md`) |
| 8.1–8.2 Checklist | [00_Proces/DefinitionOfDone.md](00_Proces/DefinitionOfDone.md), secțiunile 2–3 (fostul `CHECKLIST_REVIZUIRE.md`) |
| 8.3 Plaje de coduri de eroare | [Transactions_ErrorHandling](01_SQLServer/Transactions_ErrorHandling.md#plaje-de-coduri-de-eroare-sql-per-modul) (fostul `SQL_PROCEDURI.md`, secțiunea 5) |
