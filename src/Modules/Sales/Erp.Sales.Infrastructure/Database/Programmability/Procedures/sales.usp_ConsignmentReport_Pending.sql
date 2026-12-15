CREATE OR ALTER PROCEDURE sales.usp_ConsignmentReport_Pending
    @CompanyId   int,
    @WarehouseId int,
    @ExcludeId   bigint = NULL
AS
BEGIN
    -- Cantitatile raportate si inca nefacturate din gestiunea de consignatie (rapoartele validate, V4 3.10): stocul ramas la client = soldul gestiunii
    -- (Stocuri) minus aceste cantitati, pana cand factura FV-CSG (V5) le scoate din gestiune. Blocheaza rapoartele gestiunii (validari concurente).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT l.ItemVariantId, SUM(l.QtyBase) AS QtyBase
    FROM sales.ConsignmentReport AS r WITH (UPDLOCK, HOLDLOCK)
    JOIN sales.ConsignmentReportLine AS l ON l.ReportId = r.Id
    WHERE r.CompanyId = @CompanyId AND r.ConsignmentWarehouseId = @WarehouseId AND r.[Status] = 3 AND r.Id <> ISNULL(@ExcludeId, 0)
    GROUP BY l.ItemVariantId;
END;
