CREATE OR ALTER PROCEDURE sales.usp_Item_Merge
    @KeptItemId   int,
    @MergedItemId int,
    @UserId       int
AS
BEGIN
    -- SP-25, exceptie: unificare sau consumator de eveniment: lucreaza declarat pe toate firmele.
    -- Consumatorul ArticolUnificat in Vanzari (02.01, 3.6 punctul 7, decizia D6; N5.5): liniile ciornelor (oferta, comanda, proforma, aviz, factura,
    -- retur) de pe varianta implicita a articolului unit trec pe varianta implicita a celui pastrat, daca UM-ul liniei exista la pastrat cu acelasi
    -- factor; la fel codurile clientilor, liniile listelor de preturi (fara dublura pastratului) si articolul gratuit al regulilor de discount, cand
    -- UM-ul de baza e acelasi. Pretul si TVA-ul ciornei raman cum erau (se revad la validare). Documentele validate nu se ating. Idempotent.
    -- Cifrele (SP-29): Status = 1 ciorna.
    -- Filtrul pe firme (core.Company) lasa cautarea pe indecsii (CompanyId, articol) (SQL-16c, migrarea 2026.12.287). Linia de lista pe articol are
    -- ItemVariantId NULL (CK_PriceListLine_Target): conditia e scrisa ca sa se poata folosi indexul filtrat IX_PriceListLine_Item.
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

    IF @KV IS NOT NULL AND @MV IS NOT NULL
    BEGIN
        UPDATE l SET ItemVariantId = @KV FROM sales.SalesQuoteLine AS l JOIN sales.SalesQuote AS d ON d.Id = l.QuoteId
        WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.UomId IN (SELECT UomId FROM #Uom);
        UPDATE l SET ItemVariantId = @KV FROM sales.SalesOrderLine AS l JOIN sales.SalesOrder AS d ON d.Id = l.SalesOrderId
        WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.UomId IN (SELECT UomId FROM #Uom);
        UPDATE l SET ItemVariantId = @KV FROM sales.SalesProformaLine AS l JOIN sales.SalesProforma AS d ON d.Id = l.ProformaId
        WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.UomId IN (SELECT UomId FROM #Uom);
        UPDATE l SET ItemVariantId = @KV FROM sales.SalesDeliveryNoteLine AS l JOIN sales.SalesDeliveryNote AS d ON d.Id = l.DeliveryNoteId
        WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.UomId IN (SELECT UomId FROM #Uom);
        UPDATE l SET ItemVariantId = @KV FROM sales.SalesInvoiceLine AS l JOIN sales.SalesInvoice AS d ON d.Id = l.InvoiceId
        WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.UomId IN (SELECT UomId FROM #Uom);
        UPDATE l SET ItemVariantId = @KV FROM sales.CustomerReturnLine AS l JOIN sales.CustomerReturn AS d ON d.Id = l.ReturnId
        WHERE l.ItemVariantId = @MV AND d.[Status] = 1 AND l.UomId IN (SELECT UomId FROM #Uom);

        -- Codurile clientilor: fara clientii care au deja articolul pastrat in aceeasi firma.
        UPDATE c SET ItemVariantId = @KV, ModifiedAt = @Now, ModifiedBy = @UserId
        FROM sales.CustomerItem AS c
        WHERE c.ItemVariantId = @MV AND (c.OrderUomId IS NULL OR c.OrderUomId IN (SELECT UomId FROM #Uom))
          AND NOT EXISTS (SELECT 1 FROM sales.CustomerItem AS k WHERE k.ItemVariantId = @KV AND k.PartnerId = c.PartnerId AND k.CompanyKey = c.CompanyKey);

        IF @SameBase = 1
        BEGIN
            UPDATE l SET ItemVariantId = @KV
            FROM sales.PriceListLine AS l
            WHERE l.ItemVariantId = @MV
              AND NOT EXISTS (SELECT 1 FROM sales.PriceListLine AS k
                              WHERE k.PriceListId = l.PriceListId AND k.ItemVariantId = @KV AND k.MinQty = l.MinQty AND k.ValidFrom = l.ValidFrom
                                AND k.IsTemporary = l.IsTemporary);
            UPDATE sales.DiscountRule SET FreeItemVariantId = @KV, ModifiedAt = @Now, ModifiedBy = @UserId WHERE CompanyId IN (SELECT Id FROM core.Company) AND FreeItemVariantId = @MV;
        END;
    END;

    IF @SameBase = 1
        UPDATE l SET ItemId = @K
        FROM sales.PriceListLine AS l
        WHERE l.ItemId = @M AND l.ItemVariantId IS NULL
          AND NOT EXISTS (SELECT 1 FROM sales.PriceListLine AS k
                          WHERE k.PriceListId = l.PriceListId AND k.ItemId = @K AND k.ItemVariantId IS NULL AND k.MinQty = l.MinQty AND k.ValidFrom = l.ValidFrom
                            AND k.IsTemporary = l.IsTemporary);
END;
