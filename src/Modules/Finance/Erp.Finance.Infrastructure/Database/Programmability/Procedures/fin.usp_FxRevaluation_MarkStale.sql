CREATE OR ALTER PROCEDURE fin.usp_FxRevaluation_MarkStale
    @RateDate date
AS
BEGIN
    -- Consumatorul CursValutarActualizat (02.02, F4 5.2), in tranzactia lui: rularile ciorna ale lunii cursului devin „de regenerat”.
    -- Rularile validate sau stornate nu se ating; repetarea nu schimba nimic (randurile deja marcate sunt sarite).
    -- SP-25, exceptie: cursurile din core.ExchangeRate sunt comune tuturor firmelor bazei, deci evenimentul priveste ciornele tuturor firmelor;
    -- procedura nu intoarce date si e apelata numai de consumator. Predicatul pe CompanyId tine cautarea pe indexul filtrat al ciornelor
    -- (SQL-16c).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE fin.FxRevaluationRun
    SET NeedsRegeneration = 1
    WHERE CompanyId IN (SELECT Id FROM core.Company) AND Status = 1 AND PeriodYear = YEAR(@RateDate) AND PeriodMonth = MONTH(@RateDate) AND NeedsRegeneration = 0;
END;
