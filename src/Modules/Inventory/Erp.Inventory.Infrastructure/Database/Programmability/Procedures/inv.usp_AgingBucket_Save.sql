CREATE OR ALTER PROCEDURE inv.usp_AgingBucket_Save
    @CompanyId int,
    @Buckets   inv.tt_AgingBucket READONLY,
    @UserId    int
AS
BEGIN
    -- Inlocuieste intervalele de vechime ale firmei (02.05, S7 3.4): primul incepe la 0, cel mult 10, procentele intre 0 si 100. Golurile si
    -- suprapunerile nu sunt posibile: fiecare interval tine pana la urmatorul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM @Buckets WHERE FromDays = 0) OR (SELECT COUNT(*) FROM @Buckets) > 10
       OR EXISTS (SELECT 1 FROM @Buckets WHERE FromDays < 0 OR DepreciationPct NOT BETWEEN 0 AND 100)
        THROW 54809, N'Intervalele de vechime încep de la 0 zile, sunt cel mult 10 și au procentul între 0 și 100.', 1;

    MERGE inv.AgingBucket AS t
    USING (SELECT FromDays, DepreciationPct FROM @Buckets) AS s ON t.CompanyId = @CompanyId AND t.FromDays = s.FromDays
    WHEN MATCHED AND t.DepreciationPct <> s.DepreciationPct THEN
        UPDATE SET DepreciationPct = s.DepreciationPct, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHEN NOT MATCHED BY TARGET THEN
        INSERT (CompanyId, FromDays, DepreciationPct, CreatedBy) VALUES (@CompanyId, s.FromDays, s.DepreciationPct, @UserId)
    WHEN NOT MATCHED BY SOURCE AND t.CompanyId = @CompanyId THEN DELETE;

    EXEC inv.usp_AgingBucket_Get @CompanyId = @CompanyId;
END;
