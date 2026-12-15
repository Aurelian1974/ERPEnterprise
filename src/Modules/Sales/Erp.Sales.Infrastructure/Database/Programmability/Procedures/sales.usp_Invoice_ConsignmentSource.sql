CREATE OR ALTER PROCEDURE sales.usp_Invoice_ConsignmentSource
    @CompanyId int,
    @ReportId  bigint
AS
BEGIN
    -- Raportul de consum ca sursa a facturii de consignatie (02.03, V5 4.6; V4 3.10): antetul (starea, clientul, gestiunea de la client, factura care l-a
    -- preluat) si liniile, cu UM-ul de baza al articolului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT r.Id AS ReportId, r.Number, r.[Status], r.PartnerId, r.ConsignmentWarehouseId AS WarehouseId, r.PeriodTo,
           (SELECT TOP (1) i.Id FROM sales.SalesInvoice AS i WHERE i.ConsignmentReportId = r.Id) AS InvoiceId,
           l.Id AS LineId, l.[LineNo], l.ItemVariantId, it.BaseUomId AS UomId, l.QtyBase
    FROM sales.ConsignmentReport AS r
    JOIN sales.ConsignmentReportLine AS l ON l.ReportId = r.Id
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    WHERE r.Id = @ReportId AND r.CompanyId = @CompanyId
    ORDER BY l.[LineNo];
END;
