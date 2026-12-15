CREATE OR ALTER PROCEDURE inv.usp_Reservation_List
    @CompanyId     int,
    @WarehouseId   int = NULL,
    @ItemVariantId int = NULL,
    @PartnerId     int = NULL,
    @Status        tinyint = NULL,
    @OpenOnly      bit = 1,
    @WaitingOnly   bit = 0,
    @Top           int = 500,
    @Id            bigint = NULL
AS
BEGIN
    -- Rezervarile (02.05, S5 3.2, 3.3; machetele s5-02 si s5-03): pe gestiune, varianta, client si stare; cererile in asteptare in ordinea
    -- alocarii (prioritate, data ceruta, data cererii). Cantitatile: ceruta, blocata acum, in asteptare, livrata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (@Top) r.Id, r.Kind, r.Status, r.WarehouseId, w.Code AS WarehouseCode, w.DimensionValueId AS WarehouseDimensionId, r.DepotId, r.ItemVariantId,
        v.Code AS VariantCode, v.Name AS VariantName, r.LotId, l.LotCode, r.SerialId, s.SerialNo, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId,
        r.SourceLineId, r.PartnerId, p.Name AS PartnerName, r.RequiredDate, r.Priority, r.QtyRequested, r.QtyReserved - r.QtyConsumed - r.QtyReleased AS QtyReserved,
        r.QtyWaiting, r.QtyConsumed, r.ExpiresAt, r.CreatedAt, r.Reason, r.RowVersion
    FROM inv.Reservation AS r
    JOIN inv.Warehouse AS w ON w.Id = r.WarehouseId
    JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId
    LEFT JOIN inv.Lot AS l ON l.Id = r.LotId
    LEFT JOIN inv.Serial AS s ON s.Id = r.SerialId
    LEFT JOIN core.Partner AS p ON p.Id = r.PartnerId
    WHERE r.CompanyId = @CompanyId AND (@Id IS NULL OR r.Id = @Id) AND (@WarehouseId IS NULL OR r.WarehouseId = @WarehouseId)
      AND (@ItemVariantId IS NULL OR r.ItemVariantId = @ItemVariantId)
      AND (@PartnerId IS NULL OR r.PartnerId = @PartnerId) AND (@Status IS NULL OR r.Status = @Status)
      AND (@OpenOnly = 0 OR r.Status IN (1, 2, 3, 7)) AND (@WaitingOnly = 0 OR (r.QtyWaiting > 0 AND r.Kind = 1 AND r.Status IN (2, 7)))
    ORDER BY CASE WHEN @WaitingOnly = 1 THEN r.Priority END, CASE WHEN @WaitingOnly = 1 THEN r.RequiredDate END, r.CreatedAt DESC, r.Id DESC;
END;
