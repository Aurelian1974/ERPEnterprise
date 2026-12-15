CREATE OR ALTER PROCEDURE purch.usp_PurchaseRequest_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Referatul cu liniile si jurnalul aprobarilor (02.04 A2 3.1, 3.2).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.Number, r.DocDate, r.TransactionTypeId, r.RequesterUserId, u.DisplayName AS RequesterName, r.CostCenterId, r.ProjectId, r.WarehouseId, r.NeededBy,
           r.[Priority], r.Justification, r.[Status], r.EstimatedValueRon, r.RequiredLevel, r.CurrentLevel, r.SubmittedAt, r.ApprovedAt, r.CreatedBy, r.RowVersion
    FROM purch.PurchaseRequest AS r JOIN core.[User] AS u ON u.Id = r.RequesterUserId
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, l.Description, l.ItemKind, l.UomId, m.Code AS UomCode, l.UomFactor, l.Qty,
           l.ApprovedQty, l.EstimatedUnitPrice, l.EstimatedPriceSource, l.SuggestedPartnerId, l.NeededBy, l.WarehouseId, l.CostCenterId, l.ProjectId, l.LineStatus,
           l.RejectReason, l.Notes
    FROM purch.PurchaseRequestLine AS l
    JOIN purch.PurchaseRequest AS r ON r.Id = l.RequestId AND r.CompanyId = @CompanyId
    JOIN core.UnitOfMeasure AS m ON m.Id = l.UomId
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    WHERE l.RequestId = @Id
    ORDER BY l.LineNumber;

    SELECT a.Id, a.[Level], a.UserId, u.DisplayName AS UserName, a.Decision, a.DecidedAt, a.Comment
    FROM purch.PurchaseApproval AS a JOIN core.[User] AS u ON u.Id = a.UserId
    WHERE a.CompanyId = @CompanyId AND a.DocumentType = 'PurchaseRequest' AND a.DocumentId = @Id
    ORDER BY a.DecidedAt, a.Id;
END;
