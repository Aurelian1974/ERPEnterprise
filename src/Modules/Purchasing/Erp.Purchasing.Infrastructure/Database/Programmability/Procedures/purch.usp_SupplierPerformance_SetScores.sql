CREATE OR ALTER PROCEDURE purch.usp_SupplierPerformance_SetScores
    @CompanyId int,
    @Month     date,
    @Scores    nvarchar(max)
AS
BEGIN
    -- Scorul si clasa lunii, calculate de aplicatie (02.04 A7 3.2); luna inghetata ramane neschimbata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE m SET Score = s.Score, Class = s.Class
    FROM purch.SupplierPerformanceMonth AS m
    JOIN OPENJSON(@Scores) WITH (PartnerId int, Score decimal(9,4), Class tinyint) AS s ON s.PartnerId = m.PartnerId
    WHERE m.CompanyId = @CompanyId AND m.[Month] = @Month AND m.IsFrozen = 0;
END;
GO
