CREATE OR ALTER PROCEDURE inv.usp_Availability_Get
    @CompanyId     int,
    @ItemVariantId int,
    @DepotId       int = NULL
AS
BEGIN
    -- Disponibilul unui SKU pe toate gestiunile firmei (02.05, S5 3.1; macheta s5-01): in stoc, nedisponibil, rezervat, disponibil, in asteptare,
    -- in drum (tranzitul spre gestiune), cu codul gestiunii; citire fara blocare, prin aceeasi procedura ca portul de stoc.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    CREATE TABLE #Availability (
        ItemVariantId int, WarehouseId int, DepotId int, OnHand decimal(19,6), Reserved decimal(19,6), Available decimal(19,6),
        Unavailable decimal(19,6), Waiting decimal(19,6), InTransitIn decimal(19,6));
    DECLARE @Variants inv.IdList;
    INSERT INTO @Variants (Id) VALUES (@ItemVariantId);
    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'E. Europe Standard Time' AS date);
    INSERT INTO #Availability
    EXEC inv.usp_Stock_Availability @CompanyId = @CompanyId, @DepotId = @DepotId, @WarehouseId = NULL, @Variants = @Variants, @OnDate = @Today;

    SELECT a.WarehouseId, w.Code AS WarehouseCode, w.Name AS WarehouseName, w.DimensionValueId AS WarehouseDimensionId, a.DepotId, w.IsBlocked,
        a.OnHand, a.Unavailable, a.Reserved, a.Available, a.Waiting, a.InTransitIn
    FROM #Availability AS a
    JOIN inv.Warehouse AS w ON w.Id = a.WarehouseId
    ORDER BY w.Code, a.DepotId;
END;
