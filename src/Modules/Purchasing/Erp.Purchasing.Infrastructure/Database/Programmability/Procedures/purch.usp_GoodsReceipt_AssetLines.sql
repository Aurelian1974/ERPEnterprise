CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_AssetLines
    @CompanyId int,
    @LineIds   nvarchar(max) = NULL
AS
BEGIN
    -- Liniile de mijloc fix ale NIR-urilor validate (02.15 M2 3.3, pasul M2.4b; IAssetPurchaseLineReader): NonStockAssetKind = 1, fara NIR-urile de stornare si fara
    -- liniile stornate, ale firmei. @LineIds (JSON) restrange la liniile date. Valoarea liniei = netul NIR-ului (pus pe 231.PRL = 408) plus diferentele de pret ale
    -- facturilor validate luate din ea (netul facturii minus netul NIR-ului facturat, cu semn opus pe stornarile interne), adica soldul ei pe 231.PRL.
    -- Factura stornata (starea 4) ramane in suma: stornarea ei (starea 3) aduce diferenta cu semn opus.
    -- Ramasul pe ASSET_IN il calculeaza apelantul din core.DocumentLink.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id AS ReceiptId, r.Number, r.ReceiptDate, r.AccountingDate, r.PartnerId, p.Name AS PartnerName, l.Id AS LineId, l.LineNumber, l.NonStockAssetKind,
           v.ItemId, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, l.AcceptedQtyBase AS QtyBase, l.NetAmountRon,
           l.NetAmountRon + ISNULL(d.Difference, 0) AS ValueRon, l.CostCenterId, l.ProjectId, r.[Status] AS ReceiptStatus
    FROM purch.GoodsReceiptLine AS l
    JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId
    JOIN core.Partner AS p ON p.Id = r.PartnerId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    OUTER APPLY (SELECT SUM(il.NetAmountRon - il.ReceiptNetAmountRon) AS Difference
                 FROM purch.SupplierInvoiceLine AS il
                 JOIN purch.SupplierInvoice AS i ON i.Id = il.InvoiceId
                 WHERE il.SourceDocumentType = 'Purchasing.GoodsReceipt' AND il.SourceLineId = l.Id AND il.NonStockAssetKind = 1 AND i.[Status] IN (3, 4)) AS d
    WHERE r.CompanyId = @CompanyId AND l.NonStockAssetKind = 1 AND r.[Status] = 3 AND r.IsReversal = 0 AND l.AcceptedQtyBase > 0
      AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS rv WHERE rv.ReversalOfLineId = l.Id)
      AND (@LineIds IS NULL OR l.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@LineIds)))
    ORDER BY r.ReceiptDate, r.Id, l.LineNumber;
END;
