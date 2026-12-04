CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_Dispatch
    @CompanyId  int,
    @Ids        nvarchar(max),
    @VehicleNo  nvarchar(15) = NULL,
    @TrailerNo  nvarchar(15) = NULL,
    @DriverName nvarchar(100) = NULL,
    @DispatchAt datetime2(0),
    @UserId     int
AS
BEGIN
    -- Plecarea avizelor (02.03, V4 3.2, 3.4): Validat -> Plecat, cu vehiculul, remorca si soferul planului daca avizul nu are altele. Un aviz nevalidat,
    -- stornat sau o stornare nu pleaca (52360). Verificarea UIT o face aplicatia inainte (52356, 52357). Intoarce avizele plecate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @T TABLE (Id bigint PRIMARY KEY);
    INSERT INTO @T SELECT DISTINCT TRY_CAST([value] AS bigint) FROM OPENJSON(@Ids);
    IF EXISTS (SELECT 1 FROM @T AS t LEFT JOIN sales.SalesDeliveryNote AS d WITH (UPDLOCK, HOLDLOCK) ON d.Id = t.Id AND d.CompanyId = @CompanyId
               WHERE d.Id IS NULL OR d.IsReversal = 1 OR d.[Status] NOT IN (3, 6))
        THROW 52360, N'Pleacă doar avizele validate (nestornate).', 1;

    UPDATE d SET [Status] = 6, DispatchAt = ISNULL(d.DispatchAt, @DispatchAt), VehicleNo = ISNULL(d.VehicleNo, @VehicleNo),
        TrailerNo = ISNULL(d.TrailerNo, @TrailerNo), DriverName = ISNULL(d.DriverName, @DriverName), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    OUTPUT inserted.Id
    FROM sales.SalesDeliveryNote AS d JOIN @T AS t ON t.Id = d.Id
    WHERE d.[Status] = 3;
    COMMIT;
END;
