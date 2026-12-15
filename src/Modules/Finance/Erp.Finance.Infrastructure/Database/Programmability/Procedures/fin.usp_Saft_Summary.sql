CREATE OR ALTER PROCEDURE fin.usp_Saft_Summary
    @CompanyId  int,
    @From       date,
    @To         date
AS
BEGIN
    -- Rezumatul D406 al perioadei (C4 3.5): notele validate, liniile, rulajele, partenerii, facturile din registrul de TVA si amprenta datelor
    -- (notele si registrul), comparata la generare (51944) si la reinchiderea lunii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Entries int, @Lines int, @Debit decimal(19,2), @Credit decimal(19,2), @Partners int, @Invoices int, @Hash int;
    SELECT @Hash = ISNULL(CHECKSUM_AGG(CHECKSUM(Id, Number, TotalDebit, TotalCredit, Status, JournalId)), 0)
    FROM fin.JournalEntry WHERE CompanyId = @CompanyId AND Status >= 2 AND AccountingDate BETWEEN @From AND @To;
    -- Notele, liniile si rulajele raportate: fara postarile in partida simpla din clasa 8 si fara clasa 9 (ca fin.usp_Saft_Segments).
    SELECT @Entries = COUNT(DISTINCT l.EntryId), @Lines = COUNT(*), @Partners = COUNT(DISTINCT l.PartnerId),
        @Debit = ISNULL(SUM(CASE WHEN l.Side = 1 THEN l.AmountRon END), 0), @Credit = ISNULL(SUM(CASE WHEN l.Side = 2 THEN l.AmountRon END), 0)
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    JOIN fin.GlAccount AS a ON a.Id = l.AccountId
    WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @From AND @To AND a.IsOffBalance = 0 AND a.IsManagement = 0;
    SELECT @Invoices = COUNT(DISTINCT CONCAT(SourceDocumentType, '|', SourceDocumentId)),
        @Hash = @Hash ^ ISNULL(CHECKSUM_AGG(CHECKSUM(Id, BaseRon, VatRon, OperationTypeCode)), 0)
    FROM fin.VatEntry WHERE CompanyId = @CompanyId AND DocumentDate BETWEEN @From AND @To;
    -- Platile (C4.5b): notele documentelor de casa si banca, cu liniile din afara conturilor de trezorerie (ca fin.usp_Saft_ReadPayments).
    DECLARE @PaymentEntries int, @PaymentLines int, @PaymentDebit decimal(19,2), @PaymentCredit decimal(19,2);
    SELECT @PaymentEntries = COUNT(DISTINCT e.Id), @PaymentLines = COUNT(*),
        @PaymentDebit = ISNULL(SUM(CASE WHEN l.Side = 1 THEN l.AmountRon END), 0), @PaymentCredit = ISNULL(SUM(CASE WHEN l.Side = 2 THEN l.AmountRon END), 0)
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    JOIN fin.GlAccount AS a ON a.Id = l.AccountId
    WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @From AND @To
      AND e.SourceDocumentType IN ('Finance.Receipt', 'Finance.CashIn', 'Finance.Payment', 'Finance.BankStatementLine')
      AND NOT EXISTS (SELECT 1 FROM fin.TreasuryAccount AS t WHERE t.CompanyId = @CompanyId AND t.GlAccountCode = a.Code);
    SELECT @Entries AS Entries, @Lines AS Lines, @Debit AS TotalDebit, @Credit AS TotalCredit, @Partners AS Partners, @Invoices AS Invoices, @Hash AS Hash,
        @PaymentEntries AS PaymentEntries, @PaymentLines AS PaymentLines, @PaymentDebit AS PaymentDebit, @PaymentCredit AS PaymentCredit;
END;
