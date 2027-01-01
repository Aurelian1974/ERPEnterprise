CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Factura de furnizor (02.04, A5 3.2–3.4): antetul, liniile (cu numarul documentului sursa), totalurile pe cota, scadentele, repartizarile, potrivirea si, la
    -- reducerile de pret, celelalte documente ale lor; doar din firma data. [Status] 9 = anulata; IsInternalReversal 1 = stornarea interna.
    -- CreditReason (nota de credit din factura, A5 4.11): 1 = facturat in plus, 2 = se refactureaza, 3 = reducere de pret (R212); CostAdjustmentRon = corectia de cost a
    -- marfii facuta la validare de linia notei de reducere sau, pe linia de imobilizare (R214), restul de rotunjire scos de pe 231. GoodsWarehouseId = gestiunea in care a
    -- intrat marfa liniei: a NIR-ului ei sau, pe nota de reducere, a NIR-ului liniei de factura reduse (primul, cand factura a sosit inaintea marfii); IsReceivedAfter 1 =
    -- linia facturii sosite inaintea marfii, din care s-a facut un NIR (in ciorna sau validat): nota „se refactureaza” ii elibereaza NIR-ul (R218). NIR-ul in ciorna al
    -- receptiei oarbe, inca nenumarat, nu are legaturi, deci se cauta si dupa sursa liniilor lui, ca in purch.usp_SupplierInvoice_CreditContext. core.DocumentLink.State
    -- 1 = legatura in ciorna, 2 = legatura activa; GoodsReceipt.Status 1 = Ciorna, 2 = In numarare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id, i.DocKind, i.Number, i.TransactionTypeId, t.Code AS TransactionCode, t.Mode AS TransactionMode, t.Behavior, i.PartnerId, p.Name AS PartnerName,
           i.SupplierDocNo, i.DocumentDate, i.ReceivedDate, i.AccountingDate, i.CurrencyCode, i.ExchangeRate, i.ExchangeRateDate, i.IsVatOnCollection, i.IsReverseCharge,
           i.EInvoiceStatus, i.EInvoiceIndexNo, i.ReversedInvoiceId, i.IsInternalReversal, i.MatchStatus, i.ApprovalStatus, i.PaymentBlockReason, i.[Status],
           i.NetAmount, i.VatAmount, i.TotalAmount, i.NetAmountRon, i.VatAmountRon, i.TotalAmountRon, i.SupplierTotalAmount, i.CostCenterId, i.ProjectId, i.WarehouseId,
           i.ReceiptId, i.Notes, i.ValidatedAt, i.CreatedBy, i.RowVersion, i.RequiredApprovalLevel, i.CurrentApprovalLevel, i.SubmittedBy, i.CreditReason
    FROM purch.SupplierInvoice AS i
    JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
    JOIN core.Partner AS p ON p.Id = i.PartnerId
    WHERE i.Id = @Id AND i.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.LineKind, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, it.Id AS ItemId, it.IsStockable, l.UomId, u.Code AS UomCode,
           l.UomFactor, l.Qty, l.QtyBase, l.UnitPrice, l.DiscountPct, l.NetAmount, l.NetAmountRon, l.VatRateId, vr.Code AS VatRateCode, vr.[Percent] AS VatPercent,
           l.VatOperationType, l.DeductiblePct, l.VatAmount, l.VatAmountRon, l.ReceiptVatAmountRon, l.CostCenterId, l.ProjectId, l.SourceDocumentType, l.SourceDocumentId,
           l.SourceLineId, COALESCE(gr.Number, po.Number, si.Number, rt.Number) AS SourceNumber, l.Notes, l.AdvanceInvoiceId,
           l.NonStockAssetKind, l.AssetReleaseReason, l.ReceiptNetAmountRon, l.CostAdjustmentRon,
           COALESCE(gr.WarehouseId, rw.WarehouseId) AS GoodsWarehouseId,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM core.DocumentLink AS d
                                  WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.SourceLineId = l.Id
                                    AND d.ConsumptionGroup = 'RECEIVE' AND d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.State IN (1, 2))
                       OR EXISTS (SELECT 1 FROM purch.GoodsReceiptLineSource AS gs
                                  JOIN purch.GoodsReceiptLine AS gl ON gl.Id = gs.LineId
                                  JOIN purch.GoodsReceipt AS g ON g.Id = gl.ReceiptId AND g.CompanyId = @CompanyId AND g.[Status] IN (1, 2)
                                  WHERE gs.SourceDocumentType = 'Purchasing.SupplierInvoice' AND gs.SourceLineId = l.Id) THEN 1 ELSE 0 END AS bit)
               AS IsReceivedAfter,
           cc.Code AS CostCenterCode, pj.Code AS ProjectCode
    FROM purch.SupplierInvoiceLine AS l
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
    JOIN core.VatRate AS vr ON vr.Id = l.VatRateId
    LEFT JOIN core.DimensionValue AS cc ON cc.Id = l.CostCenterId
    LEFT JOIN core.DimensionValue AS pj ON pj.Id = l.ProjectId
    LEFT JOIN purch.GoodsReceipt AS gr ON l.SourceDocumentType = 'Purchasing.GoodsReceipt' AND gr.Id = l.SourceDocumentId
    LEFT JOIN purch.PurchaseOrder AS po ON l.SourceDocumentType = 'Purchasing.PurchaseOrder' AND po.Id = l.SourceDocumentId
    LEFT JOIN purch.SupplierInvoice AS si ON l.SourceDocumentType = 'Purchasing.SupplierInvoice' AND si.Id = l.SourceDocumentId
    LEFT JOIN purch.SupplierReturn AS rt ON l.SourceDocumentType = 'Purchasing.SupplierReturn' AND rt.Id = l.SourceDocumentId
    OUTER APPLY (SELECT TOP (1) x.WarehouseId
                 FROM (SELECT g.WarehouseId, g.Id
                       FROM purch.SupplierInvoiceLine AS sl JOIN purch.GoodsReceipt AS g ON g.Id = sl.SourceDocumentId AND g.CompanyId = @CompanyId
                       WHERE sl.Id = l.SourceLineId AND sl.SourceDocumentType = 'Purchasing.GoodsReceipt'
                       UNION ALL
                       SELECT g.WarehouseId, g.Id
                       FROM core.DocumentLink AS d JOIN purch.GoodsReceipt AS g ON g.Id = d.DestDocumentId AND g.CompanyId = @CompanyId
                       WHERE d.CompanyId = @CompanyId AND d.SourceDocumentType = 'Purchasing.SupplierInvoice' AND d.SourceLineId = l.SourceLineId
                         AND d.ConsumptionGroup = 'RECEIVE' AND d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.State = 2) AS x
                 WHERE l.SourceDocumentType = 'Purchasing.SupplierInvoice' AND l.CostAdjustmentRon IS NOT NULL
                 ORDER BY x.Id) AS rw
    WHERE l.InvoiceId = @Id AND i.CompanyId = @CompanyId
    ORDER BY l.LineNumber;

    SELECT x.VatRateId, vr.Code AS VatRateCode, vr.[Percent] AS VatPercent, x.VatOperationType, x.BaseAmount, x.VatCalculated, x.VatDocument, x.VatAmount
    FROM purch.SupplierInvoiceVat AS x
    JOIN purch.SupplierInvoice AS i ON i.Id = x.InvoiceId
    JOIN core.VatRate AS vr ON vr.Id = x.VatRateId
    WHERE x.InvoiceId = @Id AND i.CompanyId = @CompanyId
    ORDER BY vr.[Percent] DESC, x.VatOperationType;

    SELECT s.Seq, s.DueDate, s.Amount
    FROM purch.SupplierInvoiceSchedule AS s
    JOIN purch.SupplierInvoice AS i ON i.Id = s.InvoiceId
    WHERE s.InvoiceId = @Id AND i.CompanyId = @CompanyId
    ORDER BY s.Seq;

    -- Repartizarile si potrivirea liniilor (A5.2).
    SELECT x.LineId, x.CostCenterId, x.ProjectId, x.Pct, x.Amount, x.AmountRon
    FROM purch.SupplierInvoiceLineSplit AS x
    JOIN purch.SupplierInvoiceLine AS l ON l.Id = x.LineId
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId
    WHERE l.InvoiceId = @Id AND i.CompanyId = @CompanyId
    ORDER BY l.LineNumber, x.Id;

    SELECT m.Id, m.LineId, m.OrderLineId, m.ReceiptLineId, m.MatchedQty, m.OrderPrice, m.ReceiptPrice, m.InvoicePrice, m.QtyDiff, m.PriceDiffAmountRon, m.Result,
           m.Decision, m.Reason, m.DecidedBy, m.DecidedAt, m.LandedCostId
    FROM purch.SupplierInvoiceMatch AS m
    JOIN purch.SupplierInvoiceLine AS l ON l.Id = m.LineId
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId
    WHERE l.InvoiceId = @Id AND i.CompanyId = @CompanyId
    ORDER BY l.LineNumber;

    -- Reducerile de pret (CreditReason 3) nu sunt in core.DocumentLink, deci fisa le ia de aici: pe factura, notele care o reduc; pe nota, facturile reduse.
    SELECT o.Id AS InvoiceId, o.DocKind, o.Number, o.SupplierDocNo, o.DocumentDate, o.[Status], SUM(x.NetAmount) AS NetAmount
    FROM (SELECT nl.InvoiceId AS OtherId, nl.NetAmount
          FROM purch.SupplierInvoiceLine AS l
          JOIN purch.SupplierInvoiceLine AS nl ON nl.SourceDocumentType = 'Purchasing.SupplierInvoice' AND nl.SourceLineId = l.Id
          JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId AND n.CreditReason = 3 AND n.IsInternalReversal = 0 AND n.[Status] <> 9
          WHERE l.InvoiceId = @Id
          UNION ALL
          SELECT nl.SourceDocumentId, nl.NetAmount
          FROM purch.SupplierInvoice AS n
          JOIN purch.SupplierInvoiceLine AS nl ON nl.InvoiceId = n.Id AND nl.SourceDocumentType = 'Purchasing.SupplierInvoice'
          WHERE n.Id = @Id AND n.CompanyId = @CompanyId AND n.CreditReason = 3 AND n.IsInternalReversal = 0) AS x
    JOIN purch.SupplierInvoice AS o ON o.Id = x.OtherId AND o.CompanyId = @CompanyId
    GROUP BY o.Id, o.DocKind, o.Number, o.SupplierDocNo, o.DocumentDate, o.[Status]
    ORDER BY o.Id;
END;
