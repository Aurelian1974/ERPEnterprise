CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_SyncDelivered
    @CompanyId int,
    @OrderIds  nvarchar(max),
    @UserId    int
AS
BEGIN
    -- Starea comenzilor dupa un aviz validat sau stornat (02.03, V4 3.3, 3.8; V3 4.8): comanda confirmata fara rest pe nicio linie de articol (inchis manual
    -- plus livrat net) devine Inchisa; cea inchisa care a primit rest inapoi prin stornare redevine Confirmata. Intoarce comenzile schimbate (Id, Status).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Changed TABLE (Id bigint, [Status] tinyint);

    UPDATE o SET [Status] = CASE WHEN x.HasOpen = 1 THEN 3 ELSE 4 END, ClosedAt = CASE WHEN x.HasOpen = 1 THEN NULL ELSE SYSUTCDATETIME() END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    OUTPUT inserted.Id, inserted.[Status] INTO @Changed
    FROM sales.SalesOrder AS o
    CROSS APPLY (SELECT CASE WHEN EXISTS (SELECT 1 FROM sales.SalesOrderLine AS l
                                          LEFT JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = l.Id
                                          WHERE l.SalesOrderId = o.Id AND l.LineKind = 1 AND l.ClosedQtyBase + ISNULL(dv.DeliveredQtyBase, 0) < l.QtyBase)
                             THEN 1 ELSE 0 END AS HasOpen) AS x
    WHERE o.CompanyId = @CompanyId AND o.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@OrderIds))
      AND ((o.[Status] = 3 AND x.HasOpen = 0) OR (o.[Status] = 4 AND x.HasOpen = 1));

    SELECT Id, [Status] FROM @Changed;
END;
