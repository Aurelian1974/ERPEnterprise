CREATE OR ALTER PROCEDURE sales.usp_Return_Get
    @CompanyId int,
    @Id        bigint,
    @UserId    int,
    @Today     date
AS
BEGIN
    -- Returul cu liniile si loturile (02.03, V6 3.1), doar daca clientul e vizibil utilizatorului (V1 3.8; @UserId 0 = fara filtru). Antetul arata avizul
    -- sursa cu data livrarii (termenul politicii) si nota de credit generata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Scope tinyint = CASE WHEN @UserId = 0 THEN 1 ELSE (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId)) END;
    IF NOT EXISTS (SELECT 1 FROM sales.CustomerReturn AS r WHERE r.Id = @Id AND r.CompanyId = @CompanyId
                   AND (@Scope = 1 OR r.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today))))
        SET @Id = NULL;

    SELECT r.Id, r.Number, r.DocDate, r.TransactionTypeId, tt.Code AS TransactionCode, r.PartnerId, pa.Name AS PartnerName, r.DeliveryPointId,
           r.DeliveryNoteId, d.Number AS DeliveryNoteNumber, d.DocDate AS DeliveryNoteDate, d.DeliveredAt, r.CustomerDocRef, r.CustomerDocDate, r.WarehouseId,
           r.TargetWarehouseId, r.DepotId, r.ReasonId, rc.Code AS ReasonCode, rc.Name AS ReasonName, r.ReasonNote, r.ComplaintRef, r.RequiresPickup,
           r.ReturnPolicyId, r.PolicyOverride, r.CurrencyCode, r.QualityCheck, r.[Status], r.ApprovedAt, r.ApprovalValidUntil, r.ReceivedAt, r.VerifiedAt,
           r.ClosedAt, r.CreditNoteId, c.Number AS CreditNoteNumber, c.[Status] AS CreditNoteStatus, r.CostAmountRon, r.Notes, r.CreatedAt, r.CreatedBy,
           u.DisplayName AS CreatedByName, r.RowVersion, CAST(CASE WHEN tt.Behavior = 'Return.Deposit' THEN 1 ELSE 0 END AS bit) AS IsDeposit
    FROM sales.CustomerReturn AS r
    JOIN core.TransactionType AS tt ON tt.Id = r.TransactionTypeId
    JOIN core.Partner AS pa ON pa.Id = r.PartnerId
    JOIN sales.ReasonCode AS rc ON rc.Id = r.ReasonId
    JOIN core.[User] AS u ON u.Id = r.CreatedBy
    LEFT JOIN sales.SalesDeliveryNote AS d ON d.Id = r.DeliveryNoteId
    LEFT JOIN sales.SalesInvoice AS c ON c.Id = r.CreditNoteId
    WHERE r.Id = @Id;

    SELECT l.Id, l.[LineNo], l.DeliveryNoteLineId, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName,
           CAST(ISNULL(i.IsStockable, 0) AS bit) AS IsStockable, l.UomId, uom.Code AS UomCode, l.QtyAnnounced, l.QtyReceived, l.ReasonId, l.Disposition,
           l.DispositionQty, du.DisplayName AS DispositionByName, l.DispositionAt, l.DispositionNote, l.CreditQty, l.UninvoicedQty, l.UnitPrice, l.DiscountPct,
           l.VatRateId, l.VatPercent, l.UnitCostRon, l.CostAmountRon
    FROM sales.CustomerReturnLine AS l
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.Item AS i ON i.Id = v.ItemId
    JOIN core.UnitOfMeasure AS uom ON uom.Id = l.UomId
    LEFT JOIN core.[User] AS du ON du.Id = l.DispositionBy
    WHERE l.ReturnId = @Id
    ORDER BY l.[LineNo];

    SELECT t.Id, t.LineId, t.DeliveryNoteLotId, t.LotId, t.SerialId, nt.LotCode, nt.ExpiryDate, t.QtyBase, t.UnitCostRon, t.StockMovementId
    FROM sales.CustomerReturnLot AS t
    JOIN sales.CustomerReturnLine AS l ON l.Id = t.LineId
    LEFT JOIN sales.SalesDeliveryNoteLot AS nt ON nt.Id = t.DeliveryNoteLotId
    WHERE l.ReturnId = @Id
    ORDER BY l.[LineNo], t.Id;
END;
