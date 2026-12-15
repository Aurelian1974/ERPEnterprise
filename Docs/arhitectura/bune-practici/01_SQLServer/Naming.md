# Bune practici · SQL Server: denumiri (`SQL-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: tabele, coloane, constrângeri, indecși, proceduri, funcții, vederi, tipuri tabelă; orice SQL care scrie un identificator.
- Versiune țintă: SQL Server 2022+
- Reguli legate: [tipuri de date](DataTypes.md), [collation](Collation.md) (`SQL-24`, `SQL-25`), [proceduri](StoredProcedures.md).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „07” = [Stack tehnologic](../../07-stack-tehnologic/STACK_TEHNOLOGIC.md); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `SQL_SCHEMA.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie au fost adăugate la pasul T4, unde confirmă regula ([raport](../RAPORT-BIBLIOGRAFIE-SQL.md)).

## SQL-01 — Fiecare modul are schema lui; nimic în `dbo`, iar referințele sunt calificate cu schema
- Nivel: O
- Detalii: Fiecare modul are schema lui (`core`, `fin`, `sales`, `purch`, `inv`, `wms`, `tms`, `mfg`, `hr`, `pos`, `cons`, `crm`, `rpt`, `intg`, `fa`), plus `ids` (autentificarea: ASP.NET Core Identity, sesiuni, chei API) și schema tehnică `hangfire`; nimic în `dbo`. Lista completă e în [02 Module principale](../../02-module-principale/MODULE_PRINCIPALE.md). Toate referințele sunt calificate cu schema: `core.Partner`, nu `Partner`.
- Motiv: Schema arată cine deține obiectul (P1) și pe ea se dau drepturile de modul (`SP-19`).
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Corect: `core.Partner`
- Greșit: `Partner`, `dbo.Partner`
- Verificare: `build/check-sql-scripts.ps1`, din hook-ul pre-commit și din build-ul kitului, care refuză `dbo.`; restul manual la revizuire

## SQL-02 — Tabele și coloane în PascalCase, tabele la singular, în engleză, fără prefixe de tip
- Nivel: O
- Detalii: Tabele în PascalCase, la singular, în engleză: `SalesInvoice`, `SalesInvoiceLine`. Coloane în PascalCase: `DocumentDate`, `PartnerId`. Fără prefixe de tip (`tblX`, `strName`).
- Motiv: Un singur stil face numele previzibile, iar pe baza case sensitive o abatere e eroare la rulare (`SQL-22`).
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `SalesInvoiceLine`, `DocumentDate`
- Greșit: `tblInvoices`, `strName`, `document_date`
- Verificare: manual la revizuire

## SQL-03 — Cheia primară se numește `Id`, cheia străină `<Entitate>Id`, cu rolul în față când sunt două spre aceeași entitate
- Nivel: O
- Detalii: Cheia primară se numește `Id`; cheia străină e `<Entitate>Id` (`PartnerId`, `CompanyId`). Două chei străine spre aceeași entitate primesc rolul în față: `DeliveryPartnerId`, `InvoicePartnerId`.
- Motiv: Join-urile se pot scrie fără a deschide definiția tabelei.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `PartnerId`, `DeliveryPartnerId`, `InvoicePartnerId`
- Greșit: `Partner2Id`, `IdPartner`, `InvoiceId` ca nume de cheie primară
- Verificare: manual la revizuire

## SQL-04 — Constrângerile și indecșii au nume explicite, după tipar
- Nivel: O
- Detalii: Constrângeri și indecși cu nume explicite: `PK_<Tabel>`, `FK_<Tabel>_<TabelReferit>[_<Rol>]`, `UQ_<Tabel>_<Coloane>`, `CK_<Tabel>_<Regulă>`, `DF_<Tabel>_<Coloană>`, `IX_<Tabel>_<Coloane>`, `UX_` pentru index unic filtrat. Niciun nume generat automat de SQL Server.
- Motiv: Un nume generat de SQL Server diferă de la o bază la alta, deci o migrare ulterioară nu îl poate referi.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `CONSTRAINT FK_<Tabel>_Partner_Delivery FOREIGN KEY (DeliveryPartnerId) REFERENCES core.Partner (Id)`
- Greșit: `FOREIGN KEY (DeliveryPartnerId) REFERENCES core.Partner (Id)` fără `CONSTRAINT <nume>`; `DEFAULT 0` fără nume
- Verificare: manual la revizuire

## SQL-05 — Procedurile, funcțiile, vederile și tipurile tabelă poartă prefixul tipului lor
- Nivel: O
- Detalii: Proceduri: `<schemă>.usp_<Entitate>_<Acțiune>` (`sales.usp_Invoice_Validate`). Funcții: `<schemă>.fn_<Nume>`. Vederi: `<schemă>.v_<Nume>` pentru uz intern al modulului; `<schemă>.vw_<Nume>` pentru vederile publicate către Raportare (02.13), care sunt contract stabil și versionat (`purch.vw_PurchaseFact`). Tipuri tabelă (TVP): `<schemă>.<Nume>List` (`core.IdList`, `core.DocumentLinkLineList`).
- Motiv: Tipul obiectului se vede din nume, iar vederile `vw_` se disting ca un contract stabil pentru Raportare.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Corect: `sales.usp_Invoice_Validate`, `core.fn_UserCompanies`, `purch.vw_PurchaseFact`, `core.IdList`
- Greșit: `sales.ValidateInvoice`, `core.tt_Id`
- Verificare: manual la revizuire

## SQL-06 — Booleenele încep cu `Is`, `Has` sau `Can`; zilele se termină în `Date`, momentele în `At`
- Nivel: R
- Detalii: Coloanele booleene încep cu `Is`, `Has`, `Can` (`IsActive`, `HasAttachments`). Datele se termină în `Date` (zi) sau `At` (moment): `DocumentDate`, `ValidatedAt`.
- Motiv: Sensul și tipul coloanei se văd din nume (`SQL-08`).
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Corect: `IsActive`, `DocumentDate`, `ValidatedAt`
- Greșit: `Active`, `ValidationDate` pentru un moment
- Verificare: manual la revizuire

## SQL-22 — Orice identificator se scrie exact ca în declarație
- Nivel: O
- Detalii: Orice identificator se scrie exact ca în declarație: scheme cu litere mici (`core`), tabele și coloane în PascalCase (`core.Partner.FiscalCode`), parametri și variabile cu aceleași majuscule ca la declarare (`@InvoiceId`), vederile de sistem cu litere mici (`sys.objects`). `core.[User]` se scrie între paranteze drepte (cuvânt rezervat). Valorile codurilor tehnice (`N'ADMIN'`, `N'Sales.Invoice.Validate'`) se scriu exact.
- Motiv: Baza e case sensitive: `core.partner` sau `@invoiceid` dau eroare la rulare, nu la scriere.
- Sursă: DECIZIE-PROPRIE: decizia lui Aurelian din 14.11.2026 (baza case sensitive)
- Corect: `core.Partner.FiscalCode`, `@InvoiceId`, `core.[User]`, `sys.objects`
- Greșit: `Core.partner`, `@invoiceid`, `SYS.OBJECTS`
- Verificare: integrarea SQL pe baza case sensitive (`TST-09`, `GIT-04`)
