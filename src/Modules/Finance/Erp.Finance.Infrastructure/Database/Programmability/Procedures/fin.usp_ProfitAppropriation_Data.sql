CREATE OR ALTER PROCEDURE fin.usp_ProfitAppropriation_Data
    @CompanyId     int,
    @Year          smallint,
    @DecisionDate  date
AS
BEGIN
    -- Datele sablonului „Repartizarea profitului” (C3 3.6 pasul 6; Fin 1.27): anul financiar (Id, sfarsit, stare), contul rolului
    -- RetainedEarnings (1171) la data hotararii si profitul ramas de repartizat: soldul creditor al contului (cu analiticele lui) in anul financiar
    -- al hotararii, pana la data ei, minus repartizarile inca in ciorna. Apoi conturile planului romanesc (Id, cod, frunza, activ), pentru
    -- verificarea conturilor din sablon.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @YearId int, @YearEnd date, @YearStatus tinyint;
    SELECT @YearId = Id, @YearEnd = EndDate, @YearStatus = Status FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND [Year] = @Year;

    DECLARE @Account int = (SELECT TOP (1) AccountId FROM fin.GlAccountRoleAssignment
                            WHERE Role = 'RetainedEarnings' AND (CompanyId IS NULL OR CompanyId = @CompanyId) AND ValidFrom <= @DecisionDate
                              AND (ValidTo IS NULL OR ValidTo >= @DecisionDate)
                            ORDER BY CASE WHEN CompanyId IS NULL THEN 1 ELSE 0 END, ValidFrom DESC);
    DECLARE @Code nvarchar(20) = (SELECT Code FROM fin.GlAccount WHERE Id = @Account);
    DECLARE @From date = (SELECT StartDate FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND StartDate <= @DecisionDate AND EndDate >= @DecisionDate);

    SELECT @YearId AS FiscalYearId, @YearEnd AS YearEnd, @YearStatus AS YearStatus, @Account AS RetainedAccountId,
        ISNULL((SELECT SUM(l.CreditRon - l.DebitRon)
                FROM fin.JournalLine AS l
                JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
                JOIN fin.GlAccount AS a ON a.Id = l.AccountId
                WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN ISNULL(@From, DATEFROMPARTS(YEAR(@DecisionDate), 1, 1)) AND @DecisionDate
                  AND (a.Code = @Code OR a.Code LIKE @Code + N'.%')), 0)
        - ISNULL((SELECT SUM(p.AmountRon) FROM fin.ProfitAppropriation AS p JOIN fin.JournalEntry AS e ON e.Id = p.EntryId
                  WHERE p.CompanyId = @CompanyId AND e.Status = 1), 0) AS Available;

    SELECT a.Id, a.Code, a.IsPostable, a.IsActive
    FROM fin.GlAccount AS a JOIN fin.ChartOfAccounts AS c ON c.Id = a.ChartId AND c.Kind = 1;
END;
