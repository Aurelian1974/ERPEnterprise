CREATE OR ALTER PROCEDURE fin.usp_AltMappingRequest_List
    @ChartId    int = NULL,
    @RequestId  int = NULL,
    @OpenOnly   bit = 0,
    @Top        int = 20
AS
BEGIN
    -- SP-25, exceptie: administrare la nivelul instalarii sau al grupului (firme, utilizatori, plan alternativ): lucreaza peste firme prin definitie.
    -- Cererile de recalculare ale unui plan (cele mai noi intai) sau o cerere anume, ori cele deschise pentru job (@OpenOnly, cele mai vechi intai);
    -- apoi lunile sarite (inghetate) ale acestor cereri, ca ecranul sa le listeze (C1-A8).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Ids TABLE (Id int NOT NULL PRIMARY KEY);
    INSERT INTO @Ids (Id)
    SELECT TOP (@Top) Id FROM fin.AltMappingRequest
    WHERE (@ChartId IS NULL OR ChartId = @ChartId) AND (@RequestId IS NULL OR Id = @RequestId) AND (@OpenOnly = 0 OR Status IN (1, 2))
    ORDER BY CASE WHEN @OpenOnly = 1 THEN Id ELSE -Id END;

    SELECT r.Id, r.ChartId, r.CompanyId, r.FromDate, r.ToDate, r.Status, r.MonthsTotal, r.MonthsDone, r.MonthsSkipped, r.LineCount, r.ErrorMessage,
        r.StartedAt, r.FinishedAt, r.CreatedAt
    FROM fin.AltMappingRequest AS r JOIN @Ids AS i ON i.Id = r.Id
    ORDER BY CASE WHEN @OpenOnly = 1 THEN r.Id ELSE -r.Id END;

    SELECT m.RequestId, m.CompanyId, m.PeriodYear, m.PeriodMonth
    FROM fin.AltMappingRequestMonth AS m JOIN @Ids AS i ON i.Id = m.RequestId
    WHERE m.Status = 2
    ORDER BY m.RequestId, m.CompanyId, m.PeriodYear, m.PeriodMonth;
END;
