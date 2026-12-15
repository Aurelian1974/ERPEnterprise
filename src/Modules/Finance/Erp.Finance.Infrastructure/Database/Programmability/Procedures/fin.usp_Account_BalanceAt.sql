CREATE OR ALTER PROCEDURE fin.usp_Account_BalanceAt
    @CompanyId int,
    @AccountId int,
    @AsOf      date
AS
BEGIN
    -- Soldul contului (debit - credit) la @AsOf inclusiv, din notele validate si cele stornate (storno-ul are nota lui): baza liniilor
    -- „fractie din sold” ale notelor recurente (C2 3.8, de exemplu 1/12 din soldul 471).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT CAST(ISNULL(SUM(l.DebitRon - l.CreditRon), 0) AS decimal(19, 2))
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    WHERE e.CompanyId = @CompanyId AND l.AccountId = @AccountId AND e.Status >= 2 AND e.AccountingDate <= @AsOf;
END;
