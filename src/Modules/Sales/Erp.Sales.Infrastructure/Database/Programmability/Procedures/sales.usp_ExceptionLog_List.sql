CREATE OR ALTER PROCEDURE sales.usp_ExceptionLog_List
    @CompanyId     int,
    @From          date,
    @To            date,
    @ExceptionCode varchar(40) = NULL,
    @ApprovedBy    int = NULL,
    @PartnerId     int = NULL,
    @Skip          int = 0,
    @Take          int = 200
AS
BEGIN
    -- Jurnalul de exceptii al vanzarilor (02.03, V7 3.7), pe perioada, cu filtre dupa tip, aprobator si client; cele mai noi intai, paginat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT e.Id, e.OccurredAt, e.ExceptionCode, e.DocType, e.DocId, e.DocLineId,
           CASE e.DocType WHEN 'Sales.Order' THEN (SELECT x.Number FROM sales.SalesOrder AS x WHERE x.Id = e.DocId)
                          WHEN 'Sales.Invoice' THEN (SELECT x.Number FROM sales.SalesInvoice AS x WHERE x.Id = e.DocId)
                          WHEN 'Sales.Quote' THEN (SELECT x.Number FROM sales.SalesQuote AS x WHERE x.Id = e.DocId)
                          WHEN 'Sales.DeliveryNote' THEN (SELECT x.Number FROM sales.SalesDeliveryNote AS x WHERE x.Id = e.DocId)
                          WHEN 'Sales.CustomerReturn' THEN (SELECT x.Number FROM sales.CustomerReturn AS x WHERE x.Id = e.DocId) END AS DocNumber,
           e.PartnerId, p.Name AS PartnerName, e.AgentId, a.Name AS AgentName, e.AmountRon, e.Details, e.RequestedBy, r.DisplayName AS RequestedByName, e.ApprovedBy,
           u.DisplayName AS ApprovedByName, e.Reason
    FROM sales.ExceptionLog AS e
    LEFT JOIN core.Partner AS p ON p.Id = e.PartnerId
    LEFT JOIN sales.SalesAgent AS a ON a.Id = e.AgentId
    JOIN core.[User] AS r ON r.Id = e.RequestedBy
    JOIN core.[User] AS u ON u.Id = e.ApprovedBy
    WHERE e.CompanyId = @CompanyId AND e.OccurredAt >= @From AND e.OccurredAt < DATEADD(DAY, 1, @To)
      AND (@ExceptionCode IS NULL OR e.ExceptionCode = @ExceptionCode) AND (@ApprovedBy IS NULL OR e.ApprovedBy = @ApprovedBy) AND (@PartnerId IS NULL OR e.PartnerId = @PartnerId)
    ORDER BY e.OccurredAt DESC, e.Id DESC
    OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY;
END;
GO
