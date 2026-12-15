# Bune practici · SQL Server: proceduri stocate, tranzacții și securitate (`SP-`)

Parte din [Bune practici](BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo. Se citește la proceduri, funcții, vederi, SQL construit din C# și la orice cod de eroare `THROW`. Reguli legate: [schema](SQL_SCHEMA.md) (`SQL-`), [migrații](SQL_MIGRATII.md) (`MIG-`), [backend](BACKEND_NET.md) (`NET-07`, `NET-09`).

Trimiteri scurte: „02.01” = [Nucleu](../02-module-principale/01-nucleu/NUCLEU.md); „08” = [Instalare și actualizare](../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md).

## 1. Proceduri stocate

| ID | Nivel | Regulă |
| --- | --- | --- |
| `SP-01` | O | Orice scriere de date de business trece printr-o procedură stocată a modulului care deține tabelul (P1). Citirile simple pot fi SQL parametrizat în clasa de interogări a modulului; citirile complexe (rapoarte, căutări cu multe filtre) sunt tot proceduri. |
| `SP-02` | O | Fiecare procedură începe cu `SET NOCOUNT ON; SET XACT_ABORT ON;`. |
| `SP-03` | O | Procedurile nu deschid tranzacții proprii când sunt apelate din aplicație: tranzacția o deține `TransactionBehavior` din pipeline (02.01, flux 4.1). Procedurile apelate și din joburi SQL folosesc tiparul `@@TRANCOUNT` (tranzacție proprie doar dacă nu există una). |
| `SP-04` | O | Erorile de business se semnalează cu `THROW 5xxxx, N'mesaj', 1;` folosind un cod din plaja modulului (secțiunea 5; nu se deduce din ordinea modulelor). Codul e mapat în C# la o eroare cu cod stabil (`NET-09`). Fără `RAISERROR`, fără coduri de retur pentru erori. |
| `SP-05` | O | Fără `SELECT *`; coloanele se listează explicit, în ordinea așteptată de DTO. |
| `SP-06` | O | SQL dinamic doar cu `sp_executesql` și parametri; niciodată valori concatenate în text. Numele de obiecte dinamice (rar) trec prin `QUOTENAME` și o listă permisă. |
| `SP-07` | O | Listele (linii de document, ID-uri) se trimit ca parametru tabelă (TVP, `<schemă>.<Nume>List`, `SQL-05`), nu ca text separat prin virgulă și nu prin apeluri repetate. Tipurile generice existente (`core.IdList`, `core.BigIdList`) se refolosesc. |
| `SP-08` | O | Fără cursoare și bucle `WHILE` pe rânduri pentru prelucrări de date; se lucrează pe seturi. Excepție scrisă: algoritmi care chiar sunt secvențiali (de exemplu descărcarea FIFO, dacă nu se poate pe seturi). |
| `SP-09` | O | Condiții SARGable: fără funcții pe coloana filtrată (`WHERE DocumentDate >= @From AND DocumentDate < @To`, nu `YEAR(DocumentDate) = 2026`); tipul parametrului egal cu tipul coloanei (fără conversii implicite `nvarchar`/`varchar`). |
| `SP-10` | O | Paginare: keyset (`WHERE Id > @AfterId ORDER BY Id`) pentru liste mari și exporturi; `OFFSET/FETCH` doar pentru ecrane cu număr de pagină, cu limită maximă de 500 de rânduri pe pagină. |
| `SP-11` | R | Procedurile de căutare cu multe filtre opționale folosesc `OPTION (RECOMPILE)` sau SQL dinamic parametrizat (`SP-06`), ca să evite planuri proaste din parameter sniffing. |
| `SP-12` | R | O procedură face un singur lucru. Logica reutilizată din mai multe proceduri stă într-o procedură internă sau o funcție inline (`RETURNS TABLE`); fără funcții scalare în interogări pe multe rânduri. |
| `SP-25` | O | Izolarea pe firmă: orice procedură sau interogare pe o tabelă cu `CompanyId` primește `@CompanyId` și filtrează după el, inclusiv la citirea după `Id` (`WHERE Id = @Id AND CompanyId = @CompanyId`), deci un `Id` al altei firme dă „nu există” (404), nu date. Valoarea vine din contextul cererii (`SEC-07`). Excepție: procedurile care lucrează declarat pe toate firmele (joburi, unificarea dublurilor), cu un comentariu care o spune (`SQL-16`). |
| `SP-13` | O | Calculele fiscale și contabile (TVA, rotunjiri, totaluri) se fac într-un singur loc: în C#, în handler, cu `IPrecisionService`. Procedura stochează și verifică (de exemplu `CHECK` că totalul = suma liniilor), nu recalculează cu alte reguli. |

## 2. Tranzacții și concurență

| ID | Nivel | Regulă |
| --- | --- | --- |
| `SP-14` | O | Baza de date rulează cu `READ_COMMITTED_SNAPSHOT ON`: citirile nu blochează scrierile și nu sunt blocate de ele. Se setează la instalare. |
| `SP-15` | O | Tranzacțiile sunt scurte: fără apeluri HTTP, fișiere sau așteptări de utilizator în interiorul lor. Ce iese în afară (e-Factura, email) pleacă prin outbox după commit (P8). |
| `SP-16` | O | Citirea care precede o actualizare a aceluiași rând (sold, stoc, serie) folosește `WITH (UPDLOCK, ROWLOCK)` sau se face direct prin `UPDATE ... OUTPUT`. Ordinea de blocare e mereu aceeași (de exemplu articole sortate după `ItemId`), ca să evităm deadlock-urile. |
| `SP-17` | O | Deadlock-ul (eroarea 1205) și expirarea de blocare se reîncearcă automat de 3 ori în pipeline, cu așteptare scurtă; după aceea eroarea ajunge la utilizator ca „resursă ocupată, reîncercați”. |
| `SP-18` | O | Concurența la editare se verifică prin `RowVersion` (`SQL-11`): procedura de salvare primește versiunea citită și refuză (cod 409) dacă rândul s-a schimbat între timp. |
| `SP-22` | O | O mutare în masă (`UPDATE` pe o coloană dintr-un index unic, inclusiv filtrat, de exemplu partenerul sau articolul la unificare) exclude explicit rândurile care ar intra în conflict (`NOT EXISTS` pe cheia unică) și spune ce se întâmplă cu ele (rămân pe vechea înregistrare); nu se bazează pe eroarea 2601/2627. |
| `SP-23` | R | CTE-urile recursive pe date (lanțuri `MergedIntoId`, ierarhii) au gardă de adâncime explicită (`Depth < 50`), ca un ciclu în date să nu ducă la eroarea 530 sau la o interogare fără sfârșit. Fără gardă numai unde salvarea refuză ciclurile sau numărul de niveluri e fix (lunile unui an), spus într-un comentariu. |
| `SP-24` | O | Rapoartele, soldurile și căutările pe partener sau articol citesc înregistrarea efectivă după unificare (D6, NUCLEU §5 și §7): filtrul pe grup prin `core.fn_PartnerMembers` / `core.fn_ItemMembers`, gruparea prin `core.v_PartnerEffective`, `core.v_ItemEffective` și `core.v_ItemVariantEffective`, cu `LEFT JOIN` și `COALESCE`. Documentele validate nu se rescriu. |

## 3. Securitate în baza de date

| ID | Nivel | Regulă |
| --- | --- | --- |
| `SP-19` | O | Aplicația se conectează cu un login dedicat, fără `sysadmin` și fără `db_owner`; drepturi prin roluri de bază de date per modul (02.01, secțiunea 7). Migrațiile rulează cu o identitate separată, folosită doar la instalare și actualizare: contul Windows al operatorului installer-ului (08, secțiunea 5.8). |
| `SP-20` | O | Datele personale sensibile (CNP, salarii unde e cazul) se criptează la nivel de coloană; cheile nu stau în baza de date în clar. Detaliile vin în secțiunea 06 Securitate. |
| `SP-21` | O | Tabelele de audit și jurnalele fiscale au trigger care refuză `UPDATE` și `DELETE`. |

## 4. Șablon de procedură

(Fostul „Bune practici 3.5”, referit așa din documentele de modul.)

```sql
CREATE OR ALTER PROCEDURE sales.usp_Invoice_Validate
    @CompanyId      int,
    @InvoiceId      int,
    @RowVersion     binary(8),
    @UserId         int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;                                          -- SP-02

    -- Tranzacția e deschisă de TransactionBehavior (SP-03)
    DECLARE @Status tinyint, @CurrentVersion binary(8);

    SELECT @Status = Status, @CurrentVersion = RowVersion
    FROM sales.Invoice WITH (UPDLOCK, ROWLOCK)                  -- SP-16
    WHERE Id = @InvoiceId AND CompanyId = @CompanyId;           -- SP-25

    IF @Status IS NULL                                          -- și factura altei firme „nu există”
        THROW 52001, N'Factura nu există.', 1;                 -- SP-04
    IF @CurrentVersion <> @RowVersion
        THROW 52002, N'Factura a fost modificată de alt utilizator.', 1;  -- SP-18
    IF @Status <> 1 /* Draft */
        THROW 52003, N'Doar o ciornă poate fi validată.', 1;

    UPDATE sales.Invoice
    SET Status      = 2 /* Posted */,
        ValidatedAt = SYSUTCDATETIME(),
        ValidatedBy = @UserId,
        ModifiedAt  = SYSUTCDATETIME(),
        ModifiedBy  = @UserId
    WHERE Id = @InvoiceId AND CompanyId = @CompanyId;

    SELECT Id, Number, Status, RowVersion                        -- SP-05
    FROM sales.Invoice
    WHERE Id = @InvoiceId AND CompanyId = @CompanyId;
END;
```

Numărul se alocă înainte, în aceeași tranzacție, prin `core.usp_NumberSeries_Next` (02.01, flux 4.2); evenimentul se scrie în outbox de handler, tot în aceeași tranzacție.

## 5. Plaje de coduri de eroare SQL per modul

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
