CREATE OR ALTER PROCEDURE fin.usp_AltMappingRequest_RunNext
    @RequestId  int,
    @UserId     int
AS
BEGIN
    -- Un pas al jobului de recalculare (C1 4.4 pasul 2), in tranzactia comenzii: urmatoarea luna de facut a cererii. Luna inghetata se sare
    -- (C1-A8); altfel liniile ei se mapeaza din nou cu regulile de azi (fin.usp_AltMapping_Apply) si se scrie un rand in fin.AltMappingRun, pe numele celui care a cerut recalcularea.
    -- Fara luni ramase, cererea devine terminata. Intoarce Finished = 1 cand nu mai e nimic de facut, altfel luna tratata.
    -- SP-25, exceptie: pas de job pe cererea instalarii; firma vine din lunile cererii, pe rand.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ChartId int, @Status tinyint, @RequestedBy int;
    SELECT @ChartId = ChartId, @Status = Status, @RequestedBy = CreatedBy FROM fin.AltMappingRequest WITH (UPDLOCK) WHERE Id = @RequestId;
    IF @ChartId IS NULL
        THROW 51817, N'Cererea de recalculare nu există.', 1;

    DECLARE @CompanyId int, @Year smallint, @Month tinyint;
    IF @Status IN (1, 2)
        SELECT TOP (1) @CompanyId = CompanyId, @Year = PeriodYear, @Month = PeriodMonth
        FROM fin.AltMappingRequestMonth WITH (UPDLOCK)
        WHERE RequestId = @RequestId AND Status = 0
        ORDER BY CompanyId, PeriodYear, PeriodMonth;

    IF @CompanyId IS NULL
    BEGIN
        UPDATE fin.AltMappingRequest SET Status = 3, FinishedAt = SYSUTCDATETIME(), StartedAt = ISNULL(StartedAt, SYSUTCDATETIME()),
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @RequestId AND Status IN (1, 2);
        SELECT CAST(1 AS bit) AS Finished, CAST(NULL AS int) AS CompanyId, CAST(NULL AS smallint) AS PeriodYear, CAST(NULL AS tinyint) AS PeriodMonth,
            CAST(0 AS tinyint) AS MonthStatus, 0 AS LineCount, 0 AS UnmappedCount;
        RETURN;
    END;

    DECLARE @Lines int = 0, @Unmapped int = 0, @MonthStatus tinyint, @RunId int;
    IF EXISTS (SELECT 1 FROM fin.AltChartPeriodFreeze WHERE ChartId = @ChartId AND CompanyId = @CompanyId AND PeriodYear = @Year AND PeriodMonth = @Month)
        SET @MonthStatus = 2;
    ELSE
    BEGIN
        DECLARE @Started datetime2(3) = SYSUTCDATETIME();
        EXEC fin.usp_AltMapping_Apply @ChartId = @ChartId, @CompanyId = @CompanyId, @PeriodYear = @Year, @PeriodMonth = @Month,
            @LineCount = @Lines OUTPUT, @UnmappedCount = @Unmapped OUTPUT;
        INSERT INTO fin.AltMappingRun (ChartId, CompanyId, PeriodYear, PeriodMonth, LineCount, UnmappedCount, DurationMs, StartedAt, StartedBy)
        VALUES (@ChartId, @CompanyId, @Year, @Month, @Lines, @Unmapped, DATEDIFF(MILLISECOND, @Started, SYSUTCDATETIME()), @Started, @RequestedBy);
        SELECT @RunId = SCOPE_IDENTITY(), @MonthStatus = 1;
    END;

    UPDATE fin.AltMappingRequestMonth SET Status = @MonthStatus, LineCount = @Lines, UnmappedCount = @Unmapped, RunId = @RunId
    WHERE RequestId = @RequestId AND CompanyId = @CompanyId AND PeriodYear = @Year AND PeriodMonth = @Month;

    UPDATE fin.AltMappingRequest
    SET Status = 2, StartedAt = ISNULL(StartedAt, SYSUTCDATETIME()),
        MonthsDone = MonthsDone + CASE WHEN @MonthStatus = 1 THEN 1 ELSE 0 END,
        MonthsSkipped = MonthsSkipped + CASE WHEN @MonthStatus = 2 THEN 1 ELSE 0 END,
        LineCount = LineCount + @Lines, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @RequestId;

    SELECT CAST(0 AS bit) AS Finished, @CompanyId AS CompanyId, @Year AS PeriodYear, @Month AS PeriodMonth, @MonthStatus AS MonthStatus,
        @Lines AS LineCount, @Unmapped AS UnmappedCount;
END;
