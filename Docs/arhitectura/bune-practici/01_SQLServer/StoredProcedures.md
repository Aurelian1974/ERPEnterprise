# Bune practici · SQL Server: proceduri stocate (`SP-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: proceduri noi sau modificate și apelurile lor din C#.
- Versiune țintă: SQL Server 2022+
- Reguli legate: [scrierea interogărilor](TSQLCoding.md), [tranzacții și erori](Transactions_ErrorHandling.md), [denumiri](Naming.md) (`SQL-05`), calculele fiscale (`SP-13`, în [bani și rotunjiri](../05_ERP_Domain/Money_Rounding.md)).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „07” = [Stack tehnologic](../../07-stack-tehnologic/STACK_TEHNOLOGIC.md); „08” = [Instalare și actualizare](../../08-instalare-actualizare/INSTALARE_ACTUALIZARE.md). Regulile au fost mutate pe 15.12.2026 din `SQL_PROCEDURI.md`, cu textul neschimbat în „Detalii”; sursele din bibliografie au fost adăugate la pasul T4, unde confirmă regula ([raport](../RAPORT-BIBLIOGRAFIE-SQL.md)).

## SP-01 — Orice scriere de date de business trece printr-o procedură stocată a modulului care deține tabelul
- Nivel: O
- Detalii: Orice scriere de date de business trece printr-o procedură stocată a modulului care deține tabelul (P1). Citirile simple pot fi SQL parametrizat în clasa de interogări a modulului; citirile complexe (rapoarte, căutări cu multe filtre) sunt tot proceduri.
- Motiv: Modulul rămâne singurul care își schimbă datele (P1), iar regulile de scriere stau într-un singur loc.
- Sursă: DECIZIE-PROPRIE: documentul inițial, validat de Aurelian pe 14.11.2026
- Verificare: manual la revizuire

## SP-02 — Fiecare procedură începe cu `SET NOCOUNT ON; SET XACT_ABORT ON;`
- Nivel: O
- Detalii: Un declanșator nou începe cu `SET NOCOUNT ON;` (`XACT_ABORT` e pornit implicit în declanșatoare). Cele 6 declanșatoare livrate fără el rămân așa (`MIG-02`): sunt apelate numai din proceduri, de la care moștenesc opțiunea.
- Motiv: Fără `XACT_ABORT`, unele erori lasă tranzacția deschisă și pe jumătate făcută; `NOCOUNT` scoate mesajele de numărare a rândurilor.
- Sursă: SOMMARSKOG-ERR
- Verificare: `build/check-sql-scripts.ps1` (hook-ul pre-commit și `build/eod.ps1`) refuză o procedură din `Programmability/Procedures` fără cele două instrucțiuni; declanșatoarele, manual la revizuire

## SP-07 — Listele se trimit ca parametru tabelă (TVP), nu ca text separat prin virgulă și nu prin apeluri repetate
- Nivel: O
- Detalii: Listele (linii de document, ID-uri) se trimit ca parametru tabelă (TVP, `<schemă>.<Nume>List`, `SQL-05`), nu ca text separat prin virgulă și nu prin apeluri repetate. Tipurile generice existente (`core.IdList`, `core.BigIdList`) se refolosesc.
- Motiv: Un TVP e tipizat și ajunge la server într-un singur drum, pe când textul despărțit trebuie desfăcut și convertit.
- Sursă: DECIZIE-PROPRIE: documentul inițial (14.11.2026), precizat la revizuirea din 03.12.2026
- Corect: `@Lines sales.PriceChangeLineList READONLY`, `@Ids core.IdList READONLY`
- Greșit: `@Ids nvarchar(max) = N'1,2,3'`; o procedură apelată o dată pentru fiecare linie
- Verificare: manual la revizuire

## SP-25 — Orice procedură sau interogare pe o tabelă cu `CompanyId` primește `@CompanyId` și filtrează după el
- Nivel: O
- Detalii: Izolarea pe firmă: orice procedură sau interogare pe o tabelă cu `CompanyId` primește `@CompanyId` și filtrează după el, inclusiv la citirea după `Id` (`WHERE Id = @Id AND CompanyId = @CompanyId`), deci un `Id` al altei firme dă „nu există” (404), nu date. Valoarea vine din contextul cererii (`SEC-07`). Excepție: procedurile care lucrează declarat pe toate firmele (joburi, unificarea dublurilor), cu un comentariu care o spune (`SQL-16`). Precizare: după ce procedura a verificat, la început, că înregistrarea este a firmei (`WHERE Id = @Id AND CompanyId = @CompanyId`, cu `THROW` dacă lipsește), instrucțiunile următoare din aceeași procedură pot filtra numai după acel `Id` sau după cheia lui în tabelele-copil. Precizarea nu acoperă alți identificatori primiți ca parametru, în JSON sau în tipuri tabel: fiecare se verifică separat.
- Motiv: Un `Id` al altei firme, ghicit sau trimis în cerere, nu trebuie să întoarcă date (`SEC-07`).
- Sursă: DECIZIE-PROPRIE: invarianta din `AGENTS.md`, regulă validată de Aurelian pe 15.12.2026 (DR5); păstrată în locul Row-Level Security (MS-SQLSEC) prin decizia din 15.12.2026 (DS18)
- Corect: `WHERE Id = @InvoiceId AND CompanyId = @CompanyId`
- Greșit: `WHERE Id = @InvoiceId`
- Verificare: `build/check-sql-scripts.ps1` refuză o procedură care folosește o tabelă cu `CompanyId` fără parametrul `@CompanyId` și fără comentariul `-- SP-25, exceptie: …` ([excepții](../00_Proces/Exceptii.md)); refuză și un parametru după care se caută într-o tabelă cu `CompanyId` (`Id = @Param`, `Id IN (@Param, …)`), dacă nicio instrucțiune a procedurii nu îi verifică firma. Identificatorii din JSON, din tipuri tabel și din coloanele cu alt nume decât `Id` se verifică manual la revizuire. Inventarul excepțiilor e în [planul revizuirii](../PLAN-REVIZUIRE.md), secțiunea 5

## SP-29 — Cifrele cu înțeles dintr-o procedură, funcție sau view sunt explicate în comentariul de la început
- Nivel: O
- Detalii: Orice cifră care înseamnă o stare, un fel sau un tip (`[Status] = 3`, `LineKind = 3`, `ConsumerKind` 1 și 2), comparată, scrisă sau întoarsă de o procedură, funcție sau view, e explicată în comentariul de la începutul obiectului: coloana și ce reprezintă fiecare valoare folosită. Se aplică obiectelor noi și celor modificate de un pas; cele existente își primesc explicațiile când sunt atinse, fără o trecere separată peste ele. Comentariul de pe linie (`/* Draft */`) poate rămâne, dar nu ține locul celui de la început. Nu cer explicație cantitățile, limitele și plajele (`TOP (500)`, `Depth < 50`) și nici codurile `THROW`.
- Motiv: Cine citește procedura înțelege condiția fără să caute constrângerea tabelului sau enumerarea din C#, iar o valoare schimbată din greșeală se vede la revizuire.
- Sursă: DECIZIE-PROPRIE: cererea lui Aurelian din 23.12.2026 (R198), validată de el în aceeași zi
- Corect: `-- Liniile de cost (LineKind = 3) ale unei facturi validate ([Status] = 3) …` la începutul procedurii care filtrează `l.LineKind = 3 AND i.[Status] = 3`
- Greșit: `WHERE i.[Status] = 3` într-o procedură al cărei comentariu de început nu spune ce stare e 3
- Verificare: manual la revizuire

## Șablon de procedură

(Fostul „Bune practici 3.5”, referit așa din documentele de modul.)

```sql
CREATE OR ALTER PROCEDURE sales.usp_Invoice_Validate
    @CompanyId      int,
    @InvoiceId      int,
    @RowVersion     binary(8),
    @UserId         int
AS
BEGIN
    -- Validează factura. Status: 1 = ciornă (Draft), 2 = validată (Posted).   -- SP-29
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
