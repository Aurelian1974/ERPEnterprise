CREATE OR ALTER PROCEDURE sales.usp_SalesTarget_Save
    @CompanyId int,
    @Year      smallint,
    @Month     tinyint,
    @Targets   nvarchar(max),
    @UserId    int
AS
BEGIN
    -- Tintele unei luni (02.03, V7 3.3): scrie sau inlocuieste valoarea fiecarei tinte date (dimensiune, element, masura); valoarea goala sterge tinta.
    -- Aceeasi tinta de doua ori in cerere (52810); luna, dimensiune sau masura invalida (52811).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @T TABLE (Dimension tinyint NOT NULL, DimensionId int NOT NULL, Measure tinyint NOT NULL, TargetValue decimal(19,4) NULL);
    INSERT INTO @T SELECT Dimension, DimensionId, Measure, TargetValue
    FROM OPENJSON(@Targets) WITH (Dimension tinyint, DimensionId int, Measure tinyint, TargetValue decimal(19,4));

    IF ISNULL(@Month, 0) NOT BETWEEN 1 AND 12 OR ISNULL(@Year, 0) NOT BETWEEN 2000 AND 2100
       OR EXISTS (SELECT 1 FROM @T WHERE Dimension NOT BETWEEN 1 AND 6 OR Measure NOT BETWEEN 1 AND 4 OR TargetValue < 0)
        THROW 52811, N'Ținta are date invalide.', 1;
    IF EXISTS (SELECT 1 FROM @T GROUP BY Dimension, DimensionId, Measure HAVING COUNT(*) > 1)
        THROW 52810, N'Există două ținte pentru aceeași lună, dimensiune și măsură.', 1;

    DELETE x FROM sales.SalesTarget AS x JOIN @T AS t ON t.Dimension = x.Dimension AND t.DimensionId = x.DimensionId AND t.Measure = x.Measure
    WHERE x.CompanyId = @CompanyId AND x.[Year] = @Year AND x.[Month] = @Month AND t.TargetValue IS NULL;

    UPDATE x SET TargetValue = t.TargetValue, ReachedOn = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM sales.SalesTarget AS x JOIN @T AS t ON t.Dimension = x.Dimension AND t.DimensionId = x.DimensionId AND t.Measure = x.Measure
    WHERE x.CompanyId = @CompanyId AND x.[Year] = @Year AND x.[Month] = @Month AND t.TargetValue IS NOT NULL AND x.TargetValue <> t.TargetValue;

    INSERT INTO sales.SalesTarget (CompanyId, [Year], [Month], Dimension, DimensionId, Measure, TargetValue, CreatedBy)
    SELECT @CompanyId, @Year, @Month, t.Dimension, t.DimensionId, t.Measure, t.TargetValue, @UserId
    FROM @T AS t
    WHERE t.TargetValue IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.SalesTarget AS x WHERE x.CompanyId = @CompanyId AND x.[Year] = @Year AND x.[Month] = @Month
                                                      AND x.Dimension = t.Dimension AND x.DimensionId = t.DimensionId AND x.Measure = t.Measure);
    COMMIT;
END;
GO
