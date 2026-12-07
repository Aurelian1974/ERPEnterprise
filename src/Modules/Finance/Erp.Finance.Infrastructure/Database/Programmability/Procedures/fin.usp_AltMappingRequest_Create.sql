CREATE OR ALTER PROCEDURE fin.usp_AltMappingRequest_Create
    @ChartId    int,
    @CompanyId  int,
    @From       date,
    @To         date,
    @UserId     int
AS
BEGIN
    -- Cererea de recalculare a maparii (C1 4.4 pasul 2): lunile cu note validate ale firmelor planului in interval, puse in coada jobului de
    -- fundal. O singura cerere deschisa pe plan (51816), ca doua recalculari sa nu rescrie aceleasi luni in paralel. Intoarce cererea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM fin.ChartOfAccounts WHERE Id = @ChartId AND Kind = 2)
        THROW 51801, N'Planul alternativ nu există.', 1;

    IF EXISTS (SELECT 1 FROM fin.AltMappingRequest WITH (UPDLOCK, HOLDLOCK) WHERE ChartId = @ChartId AND Status IN (1, 2))
        THROW 51816, N'O recalculare a acestui plan e deja în curs; așteptați să se termine.', 1;

    DECLARE @Months TABLE (CompanyId int NOT NULL, PeriodYear smallint NOT NULL, PeriodMonth tinyint NOT NULL, PRIMARY KEY (CompanyId, PeriodYear, PeriodMonth));
    INSERT INTO @Months (CompanyId, PeriodYear, PeriodMonth)
    SELECT DISTINCT l.CompanyId, l.PeriodYear, l.PeriodMonth
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId AND e.Status >= 2
    JOIN fin.ChartOfAccountsCompany AS cc ON cc.ChartId = @ChartId AND cc.CompanyId = l.CompanyId
    WHERE e.AccountingDate BETWEEN @From AND @To;

    DECLARE @Id int;
    INSERT INTO fin.AltMappingRequest (ChartId, CompanyId, FromDate, ToDate, Status, MonthsTotal, CreatedBy)
    VALUES (@ChartId, @CompanyId, @From, @To, CASE WHEN EXISTS (SELECT 1 FROM @Months) THEN 1 ELSE 3 END, (SELECT COUNT(*) FROM @Months), @UserId);
    SET @Id = SCOPE_IDENTITY();

    INSERT INTO fin.AltMappingRequestMonth (RequestId, CompanyId, PeriodYear, PeriodMonth)
    SELECT @Id, CompanyId, PeriodYear, PeriodMonth FROM @Months;

    UPDATE fin.AltMappingRequest SET FinishedAt = SYSUTCDATETIME() WHERE Id = @Id AND Status = 3;

    SELECT Id, ChartId, CompanyId, FromDate, ToDate, Status, MonthsTotal, MonthsDone, MonthsSkipped, LineCount, ErrorMessage, StartedAt, FinishedAt, CreatedAt
    FROM fin.AltMappingRequest WHERE Id = @Id;
END;
