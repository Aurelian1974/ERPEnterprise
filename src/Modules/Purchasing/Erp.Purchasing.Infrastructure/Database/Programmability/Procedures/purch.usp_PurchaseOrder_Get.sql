CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Comanda cu liniile, livrarile si jurnalul aprobarilor (02.04, A3 3). Seturile, in ordine: 1 antetul (gol daca lipseste), 2 liniile cu cantitatile
    -- primita, facturata si inchisa, in UM de baza, calculate din core.DocumentLink si core.DocumentLineClosure (A1 decizia 5; nu se stocheaza pe linie),
    -- 3 livrarile, 4 aprobarile. Repartizarea cantitatii primite pe livrari o face aplicatia (in ordinea datelor).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT o.Id, o.Number, o.DocDate, o.TransactionTypeId, t.Code AS TransactionCode, o.PartnerId, p.Name AS PartnerName, o.BuyerUserId, bu.DisplayName AS BuyerName,
           o.CurrencyCode, o.PaymentTermDays, o.AdvancePct, o.Incoterm, o.IncotermPlace, o.TransportModeCode, o.DeliveryWarehouseId, o.RequestedDate, o.DeliveryDate, o.SupplierEmail,
           o.[Language], o.NoteToSupplier, o.InternalNote, o.[Status], o.Revision, o.ConfirmationRequired, o.SupplierConfirmationRef, o.ConfirmedAt, o.NetAmount,
           o.VatAmount, o.TotalAmount, o.NetAmountRon, o.ApprovedNetAmountRon, o.RequiredLevel, o.CurrentLevel, o.SubmittedAt, o.SubmittedBy, o.SentAt, o.SentBy,
           o.ClosedAt, o.CancelledAt, o.CancelReason, o.CreatedBy, o.RowVersion
    FROM purch.PurchaseOrder AS o
    JOIN core.Partner AS p ON p.Id = o.PartnerId
    JOIN core.TransactionType AS t ON t.Id = o.TransactionTypeId
    JOIN core.[User] AS bu ON bu.Id = o.BuyerUserId
    WHERE o.Id = @Id AND o.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.ItemVariantId, v.Code AS VariantCode, CASE WHEN it.Name = v.Name THEN v.Name ELSE it.Name + N' · ' + v.Name END AS VariantName, l.UomId, u.Code AS UomCode, l.Qty, l.QtyBase, l.UnitPrice, l.DiscountPct,
           l.PriceSource, l.PriceListLineId, l.ProposedUnitPrice, l.PriceReason, l.VatRateId, r.[Percent] AS VatPercent, l.NetAmount, l.SupplierItemCode, l.CostCenterId,
           l.ProjectId, l.ConfirmedUnitPrice, l.ConfirmationState, l.IsClosed,
           ISNULL(k.Received, 0) AS ReceivedBase, ISNULL(k.Invoiced, 0) AS InvoicedBase, ISNULL(z.ClosedQty, 0) AS ClosedBase
    FROM purch.PurchaseOrderLine AS l
    JOIN purch.PurchaseOrder AS o ON o.Id = l.OrderId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
    JOIN core.VatRate AS r ON r.Id = l.VatRateId
    OUTER APPLY (
        SELECT SUM(CASE WHEN d.ConsumptionGroup = 'RECEIVE' THEN d.Qty END) AS Received, SUM(CASE WHEN d.ConsumptionGroup = 'INVOICE' THEN d.Qty END) AS Invoiced
        FROM core.DocumentLink AS d
        WHERE d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.SourceLineId = l.Id AND d.State = 2 AND d.ConsumptionGroup IN ('RECEIVE', 'INVOICE')) AS k
    OUTER APPLY (
        SELECT c.ClosedQty FROM core.DocumentLineClosure AS c
        WHERE c.SourceDocumentType = 'Purchasing.PurchaseOrder' AND c.SourceLineId = l.Id AND c.ConsumptionGroup = 'RECEIVE' AND c.ReopenedAt IS NULL) AS z
    WHERE o.Id = @Id AND o.CompanyId = @CompanyId
    ORDER BY l.LineNumber;

    SELECT s.Id, s.LineId, s.Seq, s.RequestedDate, s.Qty, s.ConfirmedDate, s.ConfirmedQty, s.ExpectedDate, s.IsOpen
    FROM purch.PurchaseOrderSchedule AS s
    JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId
    JOIN purch.PurchaseOrder AS o ON o.Id = l.OrderId
    WHERE o.Id = @Id AND o.CompanyId = @CompanyId
    ORDER BY l.LineNumber, s.Seq;

    SELECT a.Id, a.[Level], a.UserId, u.DisplayName AS UserName, a.Decision, a.DecidedAt, a.Comment
    FROM purch.PurchaseApproval AS a
    JOIN core.[User] AS u ON u.Id = a.UserId
    WHERE a.CompanyId = @CompanyId AND a.DocumentType = 'PurchaseOrder' AND a.DocumentId = @Id
    ORDER BY a.Id;
END;
