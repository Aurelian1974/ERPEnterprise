CREATE OR ALTER PROCEDURE fin.usp_ProfitAppropriation_Save
    @CompanyId       int,
    @FiscalYearId    int,
    @DecisionDate    date,
    @DecisionNumber  nvarchar(50),
    @AmountRon       decimal(19,2),
    @EntryId         bigint,
    @UserId          int
AS
BEGIN
    -- Leaga nota ciorna a repartizarii de anul financiar si de hotararea AGA (Fin 1.27), in tranzactia aplicatiei; fisierul hotararii se ataseaza
    -- dupa (fin.usp_ProfitAppropriation_SetAttachment). Intoarce Id-ul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO fin.ProfitAppropriation (CompanyId, FiscalYearId, DecisionDate, DecisionNumber, AmountRon, EntryId, CreatedBy)
    VALUES (@CompanyId, @FiscalYearId, @DecisionDate, @DecisionNumber, @AmountRon, @EntryId, @UserId);
    SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;
END;
