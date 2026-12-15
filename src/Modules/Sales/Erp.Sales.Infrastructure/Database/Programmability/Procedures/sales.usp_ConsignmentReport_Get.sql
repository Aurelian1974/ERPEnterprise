CREATE OR ALTER PROCEDURE sales.usp_ConsignmentReport_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Raportul de consum (02.03, V4 3.10, ecranul v4-08) cu liniile (articolul si UM-ul de baza).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT r.Id, r.Number, r.DocDate, r.PartnerId, p.Name AS PartnerName, r.ConsignmentWarehouseId, r.PeriodFrom, r.PeriodTo, r.[Status], r.Source, r.Note,
           r.ValidatedAt, r.CreatedAt, r.RowVersion
    FROM sales.ConsignmentReport AS r JOIN core.Partner AS p ON p.Id = r.PartnerId
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId;

    SELECT l.Id, l.[LineNo], l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, u.Code AS UomCode, l.QtyBase
    FROM sales.ConsignmentReportLine AS l
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    WHERE l.ReportId = @Id AND EXISTS (SELECT 1 FROM sales.ConsignmentReport AS r WHERE r.Id = @Id AND r.CompanyId = @CompanyId)
    ORDER BY l.[LineNo];
END;
