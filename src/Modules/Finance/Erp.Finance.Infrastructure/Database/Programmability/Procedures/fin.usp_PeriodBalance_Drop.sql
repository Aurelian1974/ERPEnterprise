CREATE OR ALTER PROCEDURE fin.usp_PeriodBalance_Drop
    @CompanyId  int,
    @PeriodId   int
AS
BEGIN
    -- Sterge soldurile lunare materializate ale unei luni (C5 3.1; Fin 1.26), la redeschiderea ei, in tranzactia schimbarii starii; balanta
    -- citeste apoi luna din linii. Nu intoarce nimic.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Start date = (SELECT StartDate FROM fin.AccountingPeriod WHERE Id = @PeriodId AND CompanyId = @CompanyId);
    IF @Start IS NULL
        THROW 51901, N'Perioada nu există.', 1;

    DELETE FROM fin.AccountPeriodBalance
    WHERE CompanyId = @CompanyId AND ChartId = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1) AND PeriodYear = YEAR(@Start) AND PeriodMonth = MONTH(@Start);
    UPDATE fin.AccountingPeriod SET BalancesBuiltAt = NULL WHERE Id = @PeriodId;
END;
