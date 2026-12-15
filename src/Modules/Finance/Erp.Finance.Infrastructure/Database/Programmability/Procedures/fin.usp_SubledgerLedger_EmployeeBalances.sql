CREATE OR ALTER PROCEDURE fin.usp_SubledgerLedger_EmployeeBalances
    @CompanyId int,
    @AsOf      date,
    @Roles     nvarchar(400)
AS
BEGIN
    -- Soldul contabil pe angajat al conturilor rolurilor date (ISubledgerLedgerQuery.GetEmployeeBalancesAsync): D − C din anul financiar al datei, pe toate
    -- liniile (si cele fara gestiune), grupat pe angajatul liniei (NULL = fara angajat). Folosit de comparatia preluarii initiale a obiectelor de inventar
    -- in folosinta cu soldul 8035, in total si pe persoana (02.15 M6.4, 65790; plan 5.1).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @YearStart date = ISNULL((SELECT StartDate FROM fin.FiscalYear WHERE CompanyId = @CompanyId AND StartDate <= @AsOf AND EndDate >= @AsOf),
        DATEFROMPARTS(YEAR(@AsOf), 1, 1));
    DECLARE @Statutory int = (SELECT Id FROM fin.ChartOfAccounts WHERE Kind = 1);

    DECLARE @Codes TABLE (Code nvarchar(20) PRIMARY KEY);
    INSERT INTO @Codes
    SELECT DISTINCT a.Code
    FROM fin.GlAccountRoleAssignment AS r JOIN fin.GlAccount AS a ON a.Id = r.AccountId
    WHERE r.Role IN (SELECT LTRIM(RTRIM(value)) FROM STRING_SPLIT(@Roles, ',')) AND (r.CompanyId IS NULL OR r.CompanyId = @CompanyId)
      AND r.ValidFrom <= @AsOf AND (r.ValidTo IS NULL OR r.ValidTo >= @AsOf);

    SELECT l.EmployeeId, SUM(l.DebitRon - l.CreditRon) AS Amount
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    JOIN fin.GlAccount AS a ON a.Id = l.AccountId AND a.ChartId = @Statutory
    WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @YearStart AND @AsOf
      AND EXISTS (SELECT 1 FROM @Codes AS c WHERE a.Code = c.Code OR a.Code LIKE c.Code + N'.%' OR a.Code LIKE c.Code + N'[0-9]%')
    GROUP BY l.EmployeeId;
END;
