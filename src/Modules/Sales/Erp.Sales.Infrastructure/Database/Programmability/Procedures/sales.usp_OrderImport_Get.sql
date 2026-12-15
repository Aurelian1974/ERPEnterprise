CREATE OR ALTER PROCEDURE sales.usp_OrderImport_Get
    @CompanyId int,
    @Id        bigint = NULL,
    @MessageId bigint = NULL
AS
BEGIN
    -- Un import (dupa @Id sau dupa unul dintre mesajele lui) cu mesajele, comenzile create si liniile cu potrivirea (V3 3.10).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Id IS NULL
        SELECT @Id = m.ImportId FROM sales.SalesOrderImportMessage AS m WHERE m.Id = @MessageId;

    SELECT i.Id, i.Format, i.ProfileId, i.FileName, i.AttachmentId, i.ImportedAt, i.ImportedBy, u.DisplayName AS ImportedByName
    FROM sales.SalesOrderImport AS i JOIN core.[User] AS u ON u.Id = i.ImportedBy
    WHERE i.Id = @Id AND i.CompanyId = @CompanyId;

    SELECT m.Id, m.MessageNo, m.CustomerOrderRef, m.CustomerOrderDate, m.BuyerFiscalCode, m.BuyerGln, m.DeliveryGln, m.PartnerId, p.Name AS PartnerName,
           m.DeliveryPointId, m.RequestedDate, m.SalesOrderId, o.Number AS SalesOrderNumber, o.[Status] AS SalesOrderStatus, m.[Status], m.ErrorText
    FROM sales.SalesOrderImportMessage AS m
    JOIN sales.SalesOrderImport AS i ON i.Id = m.ImportId AND i.CompanyId = @CompanyId
    LEFT JOIN core.Partner AS p ON p.Id = m.PartnerId
    LEFT JOIN sales.SalesOrder AS o ON o.Id = m.SalesOrderId
    WHERE m.ImportId = @Id
    ORDER BY m.MessageNo;

    SELECT l.Id, l.MessageId, l.[LineNo], l.OurCode, l.Gtin, l.CustomerCode, l.[Name], l.UomCode, l.Qty, l.UnitPrice, l.RequestedDate, l.ItemVariantId,
           v.Code AS VariantCode, l.UomId, l.MatchStatus, l.MatchStep, l.PriceDiffPct, l.OrderLineId, l.ResolvedAt
    FROM sales.SalesOrderImportLine AS l
    JOIN sales.SalesOrderImportMessage AS m ON m.Id = l.MessageId
    JOIN sales.SalesOrderImport AS i ON i.Id = m.ImportId AND i.CompanyId = @CompanyId
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    WHERE m.ImportId = @Id
    ORDER BY l.MessageId, l.[LineNo];
END;
