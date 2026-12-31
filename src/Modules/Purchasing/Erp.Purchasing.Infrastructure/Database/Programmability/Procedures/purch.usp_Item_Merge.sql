CREATE OR ALTER PROCEDURE purch.usp_Item_Merge
    @KeptItemId   int,
    @MergedItemId int,
    @UserId       int
AS
BEGIN
    -- SP-25, exceptie: unificare sau consumator de eveniment: lucreaza declarat pe toate firmele.
    -- Consumatorul ArticolUnificat in Achizitii (02.01, 3.6 punctul 7, decizia D6; N5.5): liniile ciornelor (comanda, NIR, retur fara lot si serie,
    -- factura ciorna sau de aprobat, cerere de oferta, oferta, referat, necesar) de pe varianta implicita a articolului unit trec pe varianta implicita
    -- a celui pastrat, daca UM-ul liniei exista la pastrat cu acelasi factor; la fel catalogul furnizorului, regulile de potrivire, UM-urile
    -- furnizorului si liniile listelor de preturi, fara dublurile pastratului. Articolul implicit al facturilor furnizorului (R312) si articolul de transport din setari
    -- trec si ele; amandoua sunt numai nestocabile, deci se golesc cand pastratul e de stoc. Documentele validate nu se ating. Idempotent.
    -- Cifrele (SP-29): Status = 1 ciorna; la factura si 2 in aprobare.
    -- Filtrul pe firme (core.Company) lasa cautarea pe indecsii (CompanyId, articol) (SQL-16c, migrarea 2026.12.287).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @K int = @KeptItemId, @M int = @MergedItemId, @Now datetime2(3) = SYSUTCDATETIME();
    -- Variantele implicite (fara axe); variantele cu axe ale celui unit nu au pereche si raman pe el.
    DECLARE @KV int = (SELECT Id FROM core.ItemVariant WHERE ItemId = @K AND Axis1ValueId IS NULL);
    DECLARE @MV int = (SELECT Id FROM core.ItemVariant WHERE ItemId = @M AND Axis1ValueId IS NULL);
    DECLARE @SameBase bit = CASE WHEN (SELECT BaseUomId FROM core.Item WHERE Id = @K) = (SELECT BaseUomId FROM core.Item WHERE Id = @M) THEN 1 ELSE 0 END;

    -- UM-urile cu acelasi factor la ambele articole: numai liniile in aceste UM se muta (cantitatea de baza ramane aceeasi).
    CREATE TABLE #Uom (UomId int NOT NULL PRIMARY KEY);
    IF @SameBase = 1
        INSERT INTO #Uom (UomId)
        SELECT m.UomId
        FROM core.v_ItemUom AS m
        JOIN core.v_ItemUom AS k ON k.ItemId = @K AND k.UomId = m.UomId AND k.FactorToBase = m.FactorToBase
        WHERE m.ItemId = @M;

    IF @KV IS NULL OR @MV IS NULL RETURN;

    UPDATE l SET ItemVariantId = @KV FROM purch.PurchaseOrderLine AS l JOIN purch.PurchaseOrder AS d ON d.Id = l.OrderId
    WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.UomId IN (SELECT UomId FROM #Uom);
    UPDATE l SET ItemVariantId = @KV FROM purch.GoodsReceiptLine AS l JOIN purch.GoodsReceipt AS d ON d.Id = l.ReceiptId
    WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.UomId IN (SELECT UomId FROM #Uom);
    UPDATE l SET ItemVariantId = @KV FROM purch.SupplierReturnLine AS l JOIN purch.SupplierReturn AS d ON d.Id = l.ReturnId
    WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.LotId IS NULL AND l.SerialId IS NULL AND l.UomId IN (SELECT UomId FROM #Uom);
    UPDATE l SET ItemVariantId = @KV FROM purch.SupplierInvoiceLine AS l JOIN purch.SupplierInvoice AS d ON d.Id = l.InvoiceId
    WHERE l.ItemVariantId = @MV AND d.[Status] IN (1, 2) AND l.UomId IN (SELECT UomId FROM #Uom);
    UPDATE l SET ItemVariantId = @KV FROM purch.RfqLine AS l JOIN purch.Rfq AS d ON d.Id = l.RfqId
    WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.UomId IN (SELECT UomId FROM #Uom);
    UPDATE l SET ItemVariantId = @KV FROM purch.SupplierQuotationLine AS l JOIN purch.SupplierQuotation AS d ON d.Id = l.QuotationId
    WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.UomId IN (SELECT UomId FROM #Uom);
    UPDATE l SET ItemVariantId = @KV FROM purch.PurchaseRequestLine AS l JOIN purch.PurchaseRequest AS d ON d.Id = l.RequestId
    WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.UomId IN (SELECT UomId FROM #Uom);
    UPDATE l SET ItemVariantId = @KV FROM purch.PurchaseNeedLine AS l JOIN purch.PurchaseNeed AS d ON d.Id = l.NeedId
    WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.PurchaseUomId IN (SELECT UomId FROM #Uom);

    -- Catalogul furnizorului: fara furnizorii care au deja articolul pastrat in aceeasi firma.
    UPDATE c SET ItemVariantId = @KV, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM purch.SupplierItem AS c
    WHERE c.ItemVariantId = @MV AND c.PurchaseUomId IN (SELECT UomId FROM #Uom)
      AND NOT EXISTS (SELECT 1 FROM purch.SupplierItem AS k WHERE k.ItemVariantId = @KV AND k.PartnerId = c.PartnerId AND k.CompanyKey = c.CompanyKey);
    UPDATE purch.SupplierItemMatchRule SET ItemVariantId = @KV, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND ItemVariantId = @MV;
    DECLARE @KeptExpense int = (SELECT v.Id FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId WHERE v.Id = @KV AND i.IsStockable = 0);
    UPDATE purch.SupplierTerms SET DefaultItemVariantId = @KeptExpense, ModifiedAt = @Now, ModifiedBy = @UserId
    WHERE CompanyId IN (SELECT Id FROM core.Company) AND DefaultItemVariantId = @MV;
    UPDATE purch.PurchaseSettings SET FreightItemVariantId = @KeptExpense, ModifiedAt = @Now, ModifiedBy = @UserId
    WHERE CompanyId IN (SELECT Id FROM core.Company) AND FreightItemVariantId = @MV;
    UPDATE m SET ItemVariantId = @KV, ModifiedAt = @Now, ModifiedBy = @UserId
    FROM purch.SupplierUomMap AS m
    WHERE m.ItemVariantId = @MV AND m.UomId IN (SELECT UomId FROM #Uom)
      AND NOT EXISTS (SELECT 1 FROM purch.SupplierUomMap AS k WHERE k.PartnerId = m.PartnerId AND k.SupplierUomKey = m.SupplierUomKey AND k.VariantKey = @KV);
    UPDATE l SET ItemVariantId = @KV
    FROM purch.SupplierPriceListLine AS l
    WHERE l.ItemVariantId = @MV AND l.UomId IN (SELECT UomId FROM #Uom)
      AND NOT EXISTS (SELECT 1 FROM purch.SupplierPriceListLine AS k
                      WHERE k.PriceListId = l.PriceListId AND k.ItemVariantId = @KV AND k.UomId = l.UomId AND k.MinQty = l.MinQty
                        AND k.LineValidFrom = l.LineValidFrom);
END;
