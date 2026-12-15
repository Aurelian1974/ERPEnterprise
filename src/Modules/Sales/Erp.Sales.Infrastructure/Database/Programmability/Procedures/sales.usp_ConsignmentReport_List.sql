CREATE OR ALTER PROCEDURE sales.usp_ConsignmentReport_List
    @CompanyId int,
    @PartnerId int = NULL,
    @Status    tinyint = NULL
AS
BEGIN
    -- Rapoartele de consum ale firmei (02.03, V4 3.10), cu numarul de linii si cantitatea totala; cele mai noi primele.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT TOP (500) r.Id, r.Number, r.DocDate, r.PartnerId, p.Name AS PartnerName, r.ConsignmentWarehouseId, r.PeriodFrom, r.PeriodTo, r.[Status], r.Source,
           (SELECT COUNT(*) FROM sales.ConsignmentReportLine AS l WHERE l.ReportId = r.Id) AS LineCount,
           ISNULL((SELECT SUM(l.QtyBase) FROM sales.ConsignmentReportLine AS l WHERE l.ReportId = r.Id), 0) AS TotalQtyBase
    FROM sales.ConsignmentReport AS r JOIN core.Partner AS p ON p.Id = r.PartnerId
    WHERE r.CompanyId = @CompanyId AND (@PartnerId IS NULL OR r.PartnerId = @PartnerId) AND (@Status IS NULL OR r.[Status] = @Status)
    ORDER BY r.PeriodTo DESC, r.Id DESC;
END;
