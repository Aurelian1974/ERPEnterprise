CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoiceTrade_Ensure
    @CompanyId int,
    @InvoiceId bigint,
    @UserId    int
AS
BEGIN
    -- Propunerea datelor de comert exterior lipsa (02.04 A6 4.1.1 pasul 3), fara sa le schimbe pe cele existente: termenul de livrare si transportul
    -- din comanda din spatele liniilor (direct sau prin NIR), altfel din conditiile furnizorului; natura tranzactiei din conditii; tara de expediere a
    -- furnizorului (tara de origine a liniilor: din articol, ItemTradeInfo, altfel tara furnizorului); data livrarii = cel mai vechi NIR al facturii, altfel data facturii. Pe liniile de marfa: tara de origine din datele de comert exterior ale articolului, altfel a furnizorului, codul NC8
    -- efectiv al variantei (al ei, altfel al articolului, doar daca e in vigoare), masa neta din articol si cantitatea in UM suplimentara „p/st”.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PartnerId int, @DocumentDate date, @Country char(2);
    SELECT @PartnerId = i.PartnerId, @DocumentDate = i.DocumentDate, @Country = p.CountryCode
    FROM purch.SupplierInvoice AS i JOIN core.Partner AS p ON p.Id = i.PartnerId
    WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId;
    IF @PartnerId IS NULL
        THROW 50027, N'Factura nu există.', 1;

    IF NOT EXISTS (SELECT 1 FROM purch.SupplierInvoiceTrade WHERE InvoiceId = @InvoiceId)
    BEGIN
        DECLARE @OrderId bigint = (
            SELECT TOP (1) COALESCE(CASE WHEN l.SourceDocumentType = 'Purchasing.PurchaseOrder' THEN l.SourceDocumentId END, s.SourceDocumentId)
            FROM purch.SupplierInvoiceLine AS l
            LEFT JOIN purch.GoodsReceiptLineSource AS s
                ON l.SourceDocumentType = 'Purchasing.GoodsReceipt' AND s.LineId = l.SourceLineId AND s.SourceDocumentType = 'Purchasing.PurchaseOrder'
            WHERE l.InvoiceId = @InvoiceId
              AND COALESCE(CASE WHEN l.SourceDocumentType = 'Purchasing.PurchaseOrder' THEN l.SourceDocumentId END, s.SourceDocumentId) IS NOT NULL
            ORDER BY l.LineNumber);
        DECLARE @Supply date = (
            SELECT MIN(r.ReceiptDate)
            FROM purch.SupplierInvoiceLine AS l
            JOIN purch.GoodsReceipt AS r ON r.Id = l.SourceDocumentId
            WHERE l.InvoiceId = @InvoiceId AND l.SourceDocumentType = 'Purchasing.GoodsReceipt');

        INSERT INTO purch.SupplierInvoiceTrade (InvoiceId, Incoterm, IncotermPlace, TransportModeCode, TransactionNatureCode, DispatchCountryCode, SupplyDate,
            ModifiedAt, ModifiedBy)
        SELECT @InvoiceId, COALESCE(o.Incoterm, st.Incoterm), COALESCE(o.IncotermPlace, st.IncotermPlace), COALESCE(o.TransportModeCode, st.TransportModeCode),
               st.TransactionNatureCode, @Country, ISNULL(@Supply, @DocumentDate), SYSUTCDATETIME(), @UserId
        FROM (SELECT 1 AS One) AS x
        LEFT JOIN purch.PurchaseOrder AS o ON o.Id = @OrderId
        LEFT JOIN purch.SupplierTerms AS st ON st.CompanyId = @CompanyId AND st.PartnerId = @PartnerId;
    END;

    -- Liniile rescrise de salvarea facturii: datele unei linii cu alta varianta se propun din nou.
    DELETE lt FROM purch.SupplierInvoiceLineTrade AS lt
    WHERE lt.InvoiceId = @InvoiceId
      AND NOT EXISTS (SELECT 1 FROM purch.SupplierInvoiceLine AS l WHERE l.InvoiceId = lt.InvoiceId AND l.LineNumber = lt.LineNumber AND l.ItemVariantId = lt.ItemVariantId);

    INSERT INTO purch.SupplierInvoiceLineTrade (InvoiceId, LineNumber, ItemVariantId, OriginCountryCode, CnCode, NetMassKg, SupplementaryQty)
    SELECT l.InvoiceId, l.LineNumber, l.ItemVariantId, COALESCE(ti.CountryOfOriginCode, @Country), cn.Code,
           CASE WHEN it.NetWeightKg IS NOT NULL THEN CONVERT(decimal(19,6), it.NetWeightKg * l.QtyBase) END,
           CASE WHEN cn.SupplementaryUom = N'p/st' THEN l.QtyBase END
    FROM purch.SupplierInvoiceLine AS l
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS it ON it.Id = v.ItemId
    LEFT JOIN core.ItemTradeInfo AS ti ON ti.ItemId = it.Id
    LEFT JOIN core.CnCode AS cn ON cn.Code = COALESCE(v.CnCode, it.CnCode) AND cn.Kind = 5 AND cn.ValidTo IS NULL
    WHERE l.InvoiceId = @InvoiceId AND l.LineKind = 1
      AND NOT EXISTS (SELECT 1 FROM purch.SupplierInvoiceLineTrade AS lt WHERE lt.InvoiceId = l.InvoiceId AND lt.LineNumber = l.LineNumber);

    EXEC purch.usp_SupplierInvoiceTrade_Get @CompanyId = @CompanyId, @InvoiceId = @InvoiceId;
END;
