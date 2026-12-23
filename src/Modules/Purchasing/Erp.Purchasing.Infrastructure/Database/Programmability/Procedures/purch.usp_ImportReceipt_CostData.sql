CREATE OR ALTER PROCEDURE purch.usp_ImportReceipt_CostData
    @CompanyId     int,
    @ReceiptId     bigint,
    @DeclarationId bigint = NULL,
    @CostLineIds   core.BigIdList READONLY
AS
BEGIN
    -- Datele costului NIR-ului de import (02.04 A6 4.4): NIR-ul si DVI-ul ales; liniile NIR-ului cu linia facturii de import din spatele lor, greutatea si volumul
    -- articolului; taxele liniilor DVI-ului pe liniile facturii; liniile de cost alese (facturi auxiliare), din @CostLineIds (core.BigIdList), doar ale firmei.
    -- Cifrele (SP-29): procedura nu compara stari sau feluri cu cifre; starile si felul liniei (LineKind) le intoarce, iar regulile le aplica handlerul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id AS ReceiptId, r.[Status] AS ReceiptStatus, d.[Status] AS DeclarationStatus, d.CustomsExchangeRate
    FROM purch.GoodsReceipt AS r
    LEFT JOIN purch.ImportCustomsDeclaration AS d ON d.Id = @DeclarationId AND d.CompanyId = @CompanyId
    WHERE r.Id = @ReceiptId AND r.CompanyId = @CompanyId;

    SELECT l.Id AS ReceiptLineId, l.ItemVariantId, l.AcceptedQtyBase, s.SourceLineId AS InvoiceLineId, ISNULL(il.QtyBase, 0) AS InvoiceQtyBase,
           ISNULL(il.NetAmount, 0) AS InvoiceNetAmount, ISNULL(il.NetAmountRon, 0) AS InvoiceNetAmountRon,
           COALESCE(it.GrossWeightKg, it.NetWeightKg) AS WeightKg, it.VolumeM3
    FROM purch.GoodsReceiptLine AS l
    JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId AND r.CompanyId = @CompanyId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    OUTER APPLY (SELECT TOP (1) x.SourceLineId FROM purch.GoodsReceiptLineSource AS x WHERE x.LineId = l.Id AND x.SourceDocumentType = 'Purchasing.SupplierInvoice') AS s
    LEFT JOIN purch.SupplierInvoiceLine AS il ON il.Id = s.SourceLineId
    WHERE l.ReceiptId = @ReceiptId
    ORDER BY l.LineNumber;

    SELECT dl.Id AS DeclarationLineId, s.InvoiceLineId, dl.DutyRon + dl.AdditionalDutyRon + dl.ExciseRon + dl.OtherTaxesRon AS TaxesRon,
           il.NetAmountRon AS InvoiceLineNetAmountRon,
           (SELECT SUM(il2.NetAmountRon) FROM purch.ImportCustomsDeclarationSource AS s2 JOIN purch.SupplierInvoiceLine AS il2 ON il2.Id = s2.InvoiceLineId
            WHERE s2.LineId = dl.Id) AS DeclarationLineNetAmountRon
    FROM purch.ImportCustomsDeclarationLine AS dl
    JOIN purch.ImportCustomsDeclaration AS d ON d.Id = dl.DeclarationId AND d.CompanyId = @CompanyId
    JOIN purch.ImportCustomsDeclarationSource AS s ON s.LineId = dl.Id
    JOIN purch.SupplierInvoiceLine AS il ON il.Id = s.InvoiceLineId
    WHERE dl.DeclarationId = @DeclarationId;

    SELECT il.Id AS InvoiceLineId, il.InvoiceId, il.LineKind, i.[Status] AS InvoiceStatus, il.NetAmountRon
    FROM @CostLineIds AS j
    JOIN purch.SupplierInvoiceLine AS il ON il.Id = j.Id
    JOIN purch.SupplierInvoice AS i ON i.Id = il.InvoiceId AND i.CompanyId = @CompanyId;
END;
