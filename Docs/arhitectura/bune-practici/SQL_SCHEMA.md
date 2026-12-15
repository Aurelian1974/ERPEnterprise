# Bune practici · SQL Server: schemă și date (`SQL-`)

Parte din [Bune practici](BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo. Se citește la tabele, coloane, chei, indecși și orice SQL care atinge denumiri sau collation. Reguli legate: [proceduri](SQL_PROCEDURI.md) (`SP-`), [migrații](SQL_MIGRATII.md) (`MIG-`).

## 1. Denumiri

| ID | Nivel | Regulă |
| --- | --- | --- |
| `SQL-01` | O | Fiecare modul are schema lui (`core`, `fin`, `sales`, `purch`, `inv`, `wms`, `tms`, `mfg`, `hr`, `pos`, `cons`, `crm`, `rpt`, `intg`, `fa`), plus `ids` (autentificarea: ASP.NET Core Identity, sesiuni, chei API) și schema tehnică `hangfire`; nimic în `dbo`. Lista completă e în [02 Module principale](../02-module-principale/MODULE_PRINCIPALE.md). Toate referințele sunt calificate cu schema: `core.Partner`, nu `Partner`. |
| `SQL-02` | O | Tabele în PascalCase, la singular, în engleză: `SalesInvoice`, `SalesInvoiceLine`. Coloane în PascalCase: `DocumentDate`, `PartnerId`. Fără prefixe de tip (`tblX`, `strName`). |
| `SQL-03` | O | Cheia primară se numește `Id`; cheia străină e `<Entitate>Id` (`PartnerId`, `CompanyId`). Două chei străine spre aceeași entitate primesc rolul în față: `DeliveryPartnerId`, `InvoicePartnerId`. |
| `SQL-04` | O | Constrângeri și indecși cu nume explicite: `PK_<Tabel>`, `FK_<Tabel>_<TabelReferit>[_<Rol>]`, `UQ_<Tabel>_<Coloane>`, `CK_<Tabel>_<Regulă>`, `DF_<Tabel>_<Coloană>`, `IX_<Tabel>_<Coloane>`, `UX_` pentru index unic filtrat. Niciun nume generat automat de SQL Server. |
| `SQL-05` | O | Proceduri: `<schemă>.usp_<Entitate>_<Acțiune>` (`sales.usp_Invoice_Validate`). Funcții: `<schemă>.fn_<Nume>`. Vederi: `<schemă>.v_<Nume>` pentru uz intern al modulului; `<schemă>.vw_<Nume>` pentru vederile publicate către Raportare (02.13), care sunt contract stabil și versionat (`purch.vw_PurchaseFact`). Tipuri tabelă (TVP): `<schemă>.<Nume>List` (`core.IdList`, `core.DocumentLinkLineList`). |
| `SQL-06` | R | Coloanele booleene încep cu `Is`, `Has`, `Can` (`IsActive`, `HasAttachments`). Datele se termină în `Date` (zi) sau `At` (moment): `DocumentDate`, `ValidatedAt`. |

## 2. Tipuri de date

| ID | Nivel | Regulă |
| --- | --- | --- |
| `SQL-07` | O | **Prețuri și cantități:** `decimal(19,6)`; afișarea și rotunjirea se fac după politica de precizie (P7, `IPrecisionService`). **Valori și TVA:** `decimal(19,2)` în moneda documentului și în RON. **Cursuri:** `decimal(19,6)`. Niciodată `float`, `real` sau `money`. |
| `SQL-08` | O | **Zi fără oră** (dată document, dată contabilă, scadență): `date`. **Moment** (creare, validare, sincronizare): `datetime2(3)` în UTC, cu sufixul `At`. Niciodată `datetime` sau `smalldatetime`. Ora locală se calculează doar la afișare (Europe/Bucharest). |
| `SQL-09` | O | Text: `nvarchar(n)` cu lungime realistă (cod 20–50, denumire 200–250, adresă 500). `nvarchar(max)` doar pentru conținut lung (note, XML, JSON). `varchar`/`char` doar pentru coduri ASCII fixe (`char(3)` monedă, `char(2)` țară). |
| `SQL-10` | O | Enumerări: `tinyint` sau `smallint` cu `CHECK` pe valorile permise și enum C# cu aceleași valori explicite; nu se renumerotează niciodată. Pentru liste pe care clientul le extinde: tabelă nomenclator, nu enum. |
| `SQL-11` | O | Boolean: `bit NOT NULL` cu valoare implicită. Concurență optimistă: coloană `RowVersion rowversion` pe orice tabelă editabilă din interfață (verificarea: `SP-18`). |
| `SQL-12` | R | JSON în `nvarchar(max)` cu `CHECK (ISJSON(...) = 1)`, doar pentru date fără căutări frecvente (scope de drepturi, setări, atribute libere). Ce se filtrează sau se agregă stă în coloane. |

## 3. Chei, constrângeri și indecși

| ID | Nivel | Regulă |
| --- | --- | --- |
| `SQL-13` | O | **Chei primare:** `int IDENTITY` pentru nomenclatoare și antete de documente, `bigint IDENTITY` pentru tabelele care cresc mult (linii, mișcări de stoc, note contabile, audit, outbox). Cheia primară e și indexul clustered. |
| `SQL-14` | O | **`uniqueidentifier`** doar pentru date născute în afara bazei (bonuri POS offline, `EventId`, importări și sincronizări), ca o coloană `UNIQUE` separată (`ExternalId`); niciodată cheie clustered. Opțional `PublicId` pe documentele expuse în URL sau API. |
| `SQL-15` | O | Orice relație are `FOREIGN KEY` declarat; fără `ON DELETE CASCADE` pe date de business (ștergerea e o decizie explicită în procedură). Excepție: liniile unei ciorne pot avea cascadă spre antetul ciornei. |
| `SQL-16` | O | Fiecare cheie străină are index (sau e prima coloană a unui index), inclusiv coloanele de rol spre aceeași tabelă (plătitor, transportator, comisionar, furnizor sugerat) și coloanele care trimit la `core` (`PartnerId`, `ItemVariantId`) filtrate de proceduri (unificare, căutare). Pe tabelele pe firmă, indexul începe cu `CompanyId`; o procedură care lucrează pe toate firmele îl folosește cu `CompanyId IN (SELECT Id FROM core.Company)`, ca să caute în index, nu să parcurgă tabela. Regulile de business simple stau în bază: `NOT NULL`, `CHECK` (cantitate > 0, stare permisă), `UNIQUE`. |
| `SQL-17` | O | Unicitatea condiționată se face cu index unic filtrat (`WHERE FiscalCode IS NOT NULL`, `WHERE IsActive = 1`), nu în cod. |
| `SQL-18` | R | Indecșii acoperă căutările din ecrane (`INCLUDE` pentru coloanele afișate în listă). Un index nou se justifică printr-o interogare concretă; fără indecși „de rezervă”. Tabelele de documente au index pe `(CompanyId, DocumentDate)`. |
| `SQL-19` | O | Coloanele de audit pe orice tabelă de business: `CreatedAt`, `CreatedBy`, `ModifiedAt`, `ModifiedBy` (și `RowVersion`, `SQL-11`). Documentele validate au și `ValidatedAt`, `ValidatedBy`. |
| `SQL-20` | O | Datele de business nu se șterg fizic după ce au fost folosite: nomenclatoarele se dezactivează, documentele validate se stornează (P3). Ștergerea fizică e permisă doar pentru ciorne și date tehnice (outbox procesat după retenție). |

## 4. Collation și majuscule (baza este case sensitive)

Decizia lui Aurelian (14.11.2026): baza de date a clientului este **case sensitive**. Installer-ul o creează cu collation-ul de mai jos ([08 Instalare și actualizare](../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md), secțiunea 9).

| ID | Nivel | Regulă |
| --- | --- | --- |
| `SQL-21` | O | Baza are collation **`Latin1_General_100_CS_AS_SC_UTF8`** (case și accent sensitive, UTF-8 pentru `varchar`; ales de Aurelian 14.11.2026), setat la `CREATE DATABASE` de installer și verificat la fiecare actualizare. Nu se schimbă niciodată după creare. Coloanele nu primesc alt `COLLATE`, cu excepția coloanelor calculate de căutare (`SQL-25`). |
| `SQL-22` | O | Orice identificator se scrie exact ca în declarație: scheme cu litere mici (`core`), tabele și coloane în PascalCase (`core.Partner.FiscalCode`), parametri și variabile cu aceleași majuscule ca la declarare (`@InvoiceId`), vederile de sistem cu litere mici (`sys.objects`). `core.[User]` se scrie între paranteze drepte (cuvânt rezervat). Valorile codurilor tehnice (`N'ADMIN'`, `N'Sales.Invoice.Validate'`) se scriu exact. |
| `SQL-23` | O | În tabelele temporare (`#t`) coloanele text se declară `COLLATE DATABASE_DEFAULT`: `tempdb` are collation-ul serverului (case sensitive, dar diferit de al bazei, de exemplu `SQL_Latin1_General_CP1_CS_AS`; serverele case insensitive sunt refuzate de installer, 08 D33), iar fără clauză join-urile cu tabelele ERP dau „Cannot resolve the collation conflict”. Se preferă parametrii tabelă (`SP-07`) și variabilele tabelă, care iau collation-ul bazei. |
| `SQL-24` | O | Codurile introduse de utilizatori (partener, articol, gestiune, dimensiune, serie) sunt unice **fără diferență de majuscule**: coloană calculată persistată `CodeKey AS UPPER(Code) PERSISTED` cu index unic `UX_<Tabel>_CodeKey` (în locul UQ pe `Code`); valoarea afișată rămâne cum a scris-o utilizatorul. Numele de utilizator se salvează doar cu litere mici (`CHECK (UserName = LOWER(UserName))`); autentificarea caută după forma normalizată. CUI, IBAN, coduri ISO se normalizează la salvare (majuscule, fără spații). Codurile tehnice livrate (permisiuni, roluri, chei de setări) se compară exact. În C#: `NET-21`. |
| `SQL-25` | O | Căutarea după denumire din ecrane nu ține cont de majuscule și diacritice și rămâne SARGable: coloană calculată persistată `NameSearch AS (Name COLLATE Latin1_General_100_CI_AI_SC_UTF8) PERSISTED`, cu index (`INCLUDE` coloanele listei), folosită ca `WHERE NameSearch LIKE @Term + N'%'`. Fără `UPPER()`/`LOWER()` sau `COLLATE` pe coloană în `WHERE` (`SP-09`). |
