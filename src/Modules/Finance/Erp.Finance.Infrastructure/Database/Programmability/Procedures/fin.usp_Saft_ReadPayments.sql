CREATE OR ALTER PROCEDURE fin.usp_Saft_ReadPayments
    @CompanyId     int,
    @From          date,
    @To            date,
    @AfterEntryId  bigint = 0,
    @AfterLine     int = 0,
    @Take          int = 5000
AS
BEGIN
    -- O pagina din platile D406 (C4 3.5; C4.5b): notele validate ale documentelor de trezorerie (casa F1: chitante, dispozitii de incasare si de
    -- plata; banca F2: liniile de extras), fara liniile conturilor de trezorerie (5311, 5121 ale conturilor firmei), adica contrapartidele: partenerul,
    -- contul si suma in lei, din registru. In ordinea notei si a liniei, dupa cheia ultimei linii citite.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT TOP (@Take) e.Id AS EntryId, e.Number, e.AccountingDate, e.SourceDocumentType, e.SourceDocumentNumber, e.Description AS EntryDescription,
        l.LineNumber, a.Code AS AccountCode, l.Side, l.AmountRon, l.CurrencyCode, l.AmountCurrency, l.PartnerId, l.Description
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    JOIN fin.GlAccount AS a ON a.Id = l.AccountId
    WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @From AND @To
      AND e.SourceDocumentType IN ('Finance.Receipt', 'Finance.CashIn', 'Finance.Payment', 'Finance.BankStatementLine')
      AND NOT EXISTS (SELECT 1 FROM fin.TreasuryAccount AS t WHERE t.CompanyId = @CompanyId AND t.GlAccountCode = a.Code)
      AND (l.EntryId > @AfterEntryId OR (l.EntryId = @AfterEntryId AND l.LineNumber > @AfterLine))
    ORDER BY l.EntryId, l.LineNumber;
END;
