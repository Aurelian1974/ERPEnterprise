CREATE OR ALTER PROCEDURE inv.usp_TransitShipment_List
    @CompanyId     int,
    @ToWarehouseId int = NULL,
    @OpenOnly      bit = 1
AS
BEGIN
    -- Expeditiile in tranzit (02.05, S2 3.4; „De primit” si raportul Transferuri in tranzit), cu vechimea lor si nota de primire in ciorna, daca
    -- exista (cel mult una, inv.usp_TransitShipment_CreateReceipt), ca sa se poata redeschide (R240). O expeditie inchisa are o ciorna numai daca nota de
    -- predare a fost stornata inainte ca stornarea sa o anuleze: nu se mai valideaza (54114), dar se poate deschide si anula.
    -- TransitShipment.Status: 1 trimis, 2 primit partial, 3 primit, 4 primit cu diferente, 5 inchis. StockDocument.Status: 1 ciorna.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.Id, s.NpDocumentId, d.Number AS NpNumber, s.FromWarehouseId, fw.Code AS FromWarehouseCode, fw.DimensionValueId AS FromWarehouseDimensionId,
        s.ToWarehouseId, tw.Code AS ToWarehouseCode, tw.DimensionValueId AS ToWarehouseDimensionId, s.ShippedDate, s.Status,
        DATEDIFF(DAY, s.ShippedDate, CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)) AS AgeDays, nr.Id AS DraftReceiptId
    FROM inv.TransitShipment AS s
    JOIN inv.StockDocument AS d ON d.Id = s.NpDocumentId
    JOIN inv.Warehouse AS fw ON fw.Id = s.FromWarehouseId
    JOIN inv.Warehouse AS tw ON tw.Id = s.ToWarehouseId
    LEFT JOIN inv.StockDocument AS nr ON nr.CompanyId = @CompanyId AND nr.Status = 1 AND nr.DocumentType = 'NR' AND nr.TransitShipmentId = s.Id
    WHERE s.CompanyId = @CompanyId AND (@ToWarehouseId IS NULL OR s.ToWarehouseId = @ToWarehouseId) AND (@OpenOnly = 0 OR s.Status IN (1, 2))
    ORDER BY s.ShippedDate, s.Id;
END;
