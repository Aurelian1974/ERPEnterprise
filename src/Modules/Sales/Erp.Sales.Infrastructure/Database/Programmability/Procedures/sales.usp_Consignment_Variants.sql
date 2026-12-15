CREATE OR ALTER PROCEDURE sales.usp_Consignment_Variants
    @CompanyId   int,
    @WarehouseId int,
    @Variants    nvarchar(max) = NULL
AS
BEGIN
    -- Articolele stocului la client (02.03, V4 3.10; ecranul v4-08): cele trimise in gestiunea de consignatie prin avize validate, cele din rapoartele ei si
    -- cele cerute (JSON cu Id-uri), cu codul, denumirea si UM-ul de baza. Soldul lor il dau Stocurile.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    WITH ids AS (
        SELECT l.ItemVariantId FROM sales.SalesDeliveryNote AS d JOIN sales.SalesDeliveryNoteLine AS l ON l.DeliveryNoteId = d.Id
        WHERE d.CompanyId = @CompanyId AND d.ConsignmentWarehouseId = @WarehouseId AND d.IsReversal = 0 AND d.[Status] NOT IN (1, 9)
        UNION
        SELECT l.ItemVariantId FROM sales.ConsignmentReport AS r JOIN sales.ConsignmentReportLine AS l ON l.ReportId = r.Id
        WHERE r.CompanyId = @CompanyId AND r.ConsignmentWarehouseId = @WarehouseId
        UNION
        SELECT TRY_CAST([value] AS int) FROM OPENJSON(ISNULL(@Variants, N'[]'))
    )
    SELECT v.Id AS ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, u.Code AS UomCode
    FROM ids JOIN core.ItemVariant AS v ON v.Id = ids.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    ORDER BY v.Code;
END;
