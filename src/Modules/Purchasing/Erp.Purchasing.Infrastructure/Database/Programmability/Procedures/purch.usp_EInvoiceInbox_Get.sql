CREATE OR ALTER PROCEDURE purch.usp_EInvoiceInbox_Get
    @CompanyId int,
    @Id        bigint,
    @ForUpdate bit = 0
AS
BEGIN
    -- Un element al inbox-ului e-Factura (02.04, A5 3.1, a5-01): antetul cu furnizorul si factura inregistrata, apoi liniile cu potrivirea si sursa propusa.
    -- TVA-ul liniei (A5 4.7, R303): VatExemptionReason e textul din XML sau, cand furnizorul a scris numai codul, denumirea lui din nomenclator. VatRateKnown = 0 cand
    -- nicio cota din nomenclator nu are categoria si procentul liniei, deci factura nu se poate inregistra; la AE si la furnizorul din alta tara (acelasi criteriu ca in
    -- EInvoiceLineVat) cota e a sursei sau a articolului, deci e mereu 1. ItemVatRatePct = cota articolului de stoc (perioada codului ei valabila la data facturii),
    -- numai cand difera de cota normala (S) din XML si linia o ia pe cea din XML: ecranul avertizeaza.
    -- RememberMatches = bifa „tine minte” propusa la potrivirea din ecran (EInvoiceAutoLearn; firma fara setari: pornita). CostCenterCode, ProjectCode = ale regulii
    -- pe denumire care a potrivit linia (R312). SupplierUomId = UM-ul nostru din maparea generala a furnizorului pentru unitatea liniei (A1 3.5, R314): articolul nou
    -- creat din linie nu are inca mapari ale lui. @ForUpdate = 1: elementul ramane blocat pana la sfarsitul tranzactiei, ca liniile citite sa nu fie potrivite intre timp
    -- de altcineva si apoi scrise inapoi. IsStockable = 1 cand linia e potrivita cu un articol de stoc. CanReceive = 1 cand la inregistrare se poate alege gestiunea in
    -- care intra marfa (FF-REC, R313): documentul nu e nota de credit (InvoiceTypeCode = 381, care nu se inregistreaza de aici), setarea AllowInvoiceWithReceipt (firma
    -- fara setari: pornita), cel putin o linie de stoc cu cantitate pozitiva si nicio linie legata de un NIR sau de o comanda.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @LockedId bigint;
    IF @ForUpdate = 1
        SELECT @LockedId = Id FROM purch.EInvoiceInboxItem WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;

    SELECT i.Id, i.SpvIndexNo, i.InvoiceNo, i.IssueDate, i.SupplierFiscalCode, i.SupplierName, i.PartnerId, p.Name AS PartnerName, i.CurrencyCode, i.TotalAmount,
           i.InvoiceTypeCode, i.[Status], i.InvoiceId, f.Number AS InvoiceNumber, i.ReceivedAt, i.OrderReference, i.DespatchReference, i.BillingReference, i.NetAmount,
           i.VatAmount, i.DueDate, i.StatusReason, i.RowVersion,
           CAST(ISNULL((SELECT s.EInvoiceAutoLearn FROM purch.PurchaseSettings AS s WHERE s.CompanyId = @CompanyId), 1) AS bit) AS RememberMatches,
           CAST(CASE WHEN i.InvoiceTypeCode <> '381'
                      AND ISNULL((SELECT s.AllowInvoiceWithReceipt FROM purch.PurchaseSettings AS s WHERE s.CompanyId = @CompanyId), 1) = 1
                      AND EXISTS (SELECT 1 FROM purch.EInvoiceInboxLine AS l JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId JOIN core.Item AS it ON it.Id = v.ItemId
                                  WHERE l.ItemId = i.Id AND it.IsStockable = 1 AND l.Qty > 0 AND l.NetAmount >= 0)
                      AND NOT EXISTS (SELECT 1 FROM purch.EInvoiceInboxLine AS l WHERE l.ItemId = i.Id AND l.SourceLineId IS NOT NULL) THEN 1 ELSE 0 END AS bit) AS CanReceive
    FROM purch.EInvoiceInboxItem AS i
    LEFT JOIN core.Partner AS p ON p.Id = i.PartnerId
    LEFT JOIN purch.SupplierInvoice AS f ON f.Id = i.InvoiceId
    WHERE i.Id = @Id AND i.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber AS [LineNo], l.SellerItemCode, l.BuyerItemCode, l.Gtin, l.Name, l.UneceCode, l.Qty, l.UnitPrice, l.NetAmount, l.VatCategory, l.VatRatePct,
           l.VatExemptionReasonCode, COALESCE(l.VatExemptionReason, er.Name) AS VatExemptionReason,
           CAST(CASE WHEN l.VatCategory = 'AE' OR p.CountryCode <> 'RO'
                       OR EXISTS (SELECT 1 FROM core.VatRate AS k WHERE k.Category = l.VatCategory AND k.[Percent] = l.VatRatePct) THEN 1 ELSE 0 END AS bit) AS VatRateKnown,
           CASE WHEN l.VatCategory = 'S' AND ivr.[Percent] <> l.VatRatePct AND ISNULL(p.CountryCode, 'RO') = 'RO' THEN ivr.[Percent] END AS ItemVatRatePct, l.ItemVariantId,
           v.Code AS VariantCode, v.Name AS VariantName, l.UomId, u.Code AS UomCode, l.MatchStep, l.Confidence, l.SourceLineType, l.SourceDocumentId, l.SourceLineId,
           COALESCE(gr.Number, po.Number) AS SourceNumber, v.ItemId, l.CostCenterId, cc.Code AS CostCenterCode, l.ProjectId, pj.Code AS ProjectCode,
           um.UomId AS SupplierUomId,
           CAST(CASE WHEN it.Id IS NULL THEN 0 ELSE 1 END AS bit) AS IsStockable
    FROM purch.EInvoiceInboxLine AS l
    JOIN purch.EInvoiceInboxItem AS i ON i.Id = l.ItemId AND i.CompanyId = @CompanyId
    LEFT JOIN core.Partner AS p ON p.Id = i.PartnerId
    LEFT JOIN core.VatExemptionReason AS er ON er.Code = l.VatExemptionReasonCode
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
    LEFT JOIN core.Item AS it ON it.Id = v.ItemId AND it.IsStockable = 1
    OUTER APPLY (SELECT TOP (1) x.[Percent] FROM core.VatRate AS own JOIN core.VatRate AS x ON x.Code = own.Code
                 WHERE own.Id = it.DefaultVatRateId AND x.ValidFrom <= i.IssueDate AND (x.ValidTo IS NULL OR x.ValidTo >= i.IssueDate) ORDER BY x.ValidFrom DESC) AS ivr
    LEFT JOIN purch.SupplierUomMap AS um ON um.PartnerId = i.PartnerId AND um.SupplierUomKey = UPPER(LTRIM(RTRIM(l.UneceCode))) AND um.VariantKey = 0
    LEFT JOIN core.DimensionValue AS cc ON cc.Id = l.CostCenterId
    LEFT JOIN core.DimensionValue AS pj ON pj.Id = l.ProjectId
    LEFT JOIN purch.GoodsReceipt AS gr ON l.SourceLineType = 'Purchasing.GoodsReceipt' AND gr.Id = l.SourceDocumentId
    LEFT JOIN purch.PurchaseOrder AS po ON l.SourceLineType = 'Purchasing.PurchaseOrder' AND po.Id = l.SourceDocumentId
    WHERE l.ItemId = @Id
    ORDER BY l.LineNumber;
END;
