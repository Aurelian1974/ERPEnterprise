CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_AssetLines
    @CompanyId int,
    @AllLines  bit,
    @LineIds   core.BigIdList READONLY
AS
BEGIN
    -- Liniile de imobilizare ale facturilor de furnizor (02.15 M2 3.3, pasul M2.4; IAssetPurchaseLineReader): NonStockAssetKind 1 (mijloc fix) sau 2 (investitie in curs)
    -- ale facturilor validate (Status 3), fara stornarile interne, ale firmei. @AllLines = 1: toate liniile (lista se ignora); @AllLines = 0: numai liniile din @LineIds (core.BigIdList; lista goala = nicio linie). Ramasul pe grupul de consum il calculeaza
    -- apelantul din core.DocumentLink; SupplierDocNo = numarul furnizorului, pentru legarea facturii de grup de MFI-GRP (M5.8); valoarea capitalizata (netul plus TVA-ul nedeductibil) o calculeaza C#, cu aceleasi reguli ca la contare.
    -- Cifrele (SP-29): NonStockAssetKind 1 mijloc fix, 2 investitie in curs (0 linie obisnuita); SupplierInvoice.Status 3 Validata; DocKind 1 Factura (2 Avans,
    -- 3 Nota de credit).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id AS InvoiceId, ISNULL(i.Number, i.SupplierDocNo) AS Number, i.DocumentDate, i.AccountingDate, i.PartnerId, p.Name AS PartnerName, l.Id AS LineId,
           l.LineNumber, l.NonStockAssetKind, v.ItemId, l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, l.QtyBase, l.NetAmountRon, l.VatAmountRon,
           l.DeductiblePct, l.VatOperationType, COALESCE(l.CostCenterId, i.CostCenterId) AS CostCenterId, COALESCE(l.ProjectId, i.ProjectId) AS ProjectId,
           i.[Status] AS InvoiceStatus, i.SupplierDocNo
    FROM purch.SupplierInvoiceLine AS l
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId
    JOIN core.Partner AS p ON p.Id = i.PartnerId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    WHERE i.CompanyId = @CompanyId AND l.NonStockAssetKind > 0 AND i.[Status] = 3 AND i.DocKind = 1 AND i.IsInternalReversal = 0
      AND (l.SourceDocumentType IS NULL OR l.SourceDocumentType <> 'Purchasing.GoodsReceipt')
      AND (@AllLines = 1 OR l.Id IN (SELECT x.Id FROM @LineIds AS x))
    ORDER BY i.DocumentDate, i.Id, l.LineNumber;
END;
