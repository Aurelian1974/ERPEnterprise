CREATE OR ALTER PROCEDURE sales.usp_SalesDocument_Source
    @CompanyId    int,
    @DocumentType tinyint,
    @Mode         tinyint,
    @Ids          nvarchar(max) = NULL,
    @Statuses     nvarchar(max) = NULL,
    @PartnerId    int = NULL,
    @WarehouseId  int = NULL,
    @CurrencyCode char(3) = NULL
AS
BEGIN
    -- Oferta (@DocumentType 1), comanda (2), avizul (3), dispozitia (4) si factura (5) ca documente sursa pentru legaturi (02.03, V3 4.4, V4 3.3; ILinkableDocumentSource din Nucleu
    -- 3.6.2). @Mode 1: documentele numerotate cu linii de articol (starile din @Statuses, clientul, gestiunea si moneda ca filtre); @Mode 2: liniile de articol
    -- ale documentelor din @Ids (JSON), doar din firma data, cu cantitatea de baza (oferta acceptata: cantitatea acceptata; comanda: fara restul inchis
    -- manual, plus cantitatea stornata de pe avize, fiindca legaturile DELIVER ale avizelor stornate raman active; avizul: cantitatea liniei, iar limita
    -- intre grupuri o pune modulul, sub blocarea avizului: stornarea nu trece de partea nefacturata, 52016, factura V5 nu trece de partea nestornata);
    -- @Mode 3: cate documente folosesc o tranzactie (@Ids = identificatorul tranzactiei).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @DocumentType = 1
    BEGIN
        IF @Mode = 1
            SELECT q.Id AS DocumentId, q.Number, q.DocDate, q.[Status], q.PartnerId, p.Name AS PartnerName, q.CurrencyCode
            FROM sales.SalesQuote AS q JOIN core.Partner AS p ON p.Id = q.PartnerId
            WHERE q.CompanyId = @CompanyId AND q.Number IS NOT NULL
              AND (@Statuses IS NULL OR q.[Status] IN (SELECT TRY_CAST([value] AS tinyint) FROM OPENJSON(@Statuses)))
              AND (@PartnerId IS NULL OR q.PartnerId = @PartnerId) AND (@WarehouseId IS NULL OR q.WarehouseId = @WarehouseId)
              AND (@CurrencyCode IS NULL OR q.CurrencyCode = @CurrencyCode)
            ORDER BY q.DocDate DESC, q.Id DESC;
        ELSE IF @Mode = 2
            SELECT q.Id AS DocumentId, l.Id AS LineId, q.[Status] AS DocumentStatus,
                   CAST(CASE WHEN l.AcceptedQty IS NOT NULL AND l.Qty > 0 THEN l.AcceptedQty * l.QtyBase / l.Qty ELSE l.QtyBase END AS decimal(19,6)) AS Qty,
                   v.Code + N' · ' + v.Name AS Label, u.Code AS Unit
            FROM sales.SalesQuote AS q
            JOIN sales.SalesQuoteLine AS l ON l.QuoteId = q.Id AND l.LineKind = 1
            JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
            JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
            WHERE q.CompanyId = @CompanyId AND q.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@Ids))
            ORDER BY q.Id, l.[LineNo];
        ELSE
            SELECT COUNT(*) AS Total FROM sales.SalesQuote WHERE TransactionTypeId = TRY_CAST(@Ids AS int);
        RETURN;
    END;

    IF @DocumentType = 3
    BEGIN
        IF @Mode = 1
            SELECT d.Id AS DocumentId, d.Number, d.DocDate, d.[Status], d.PartnerId, p.Name AS PartnerName, d.CurrencyCode
            FROM sales.SalesDeliveryNote AS d JOIN core.Partner AS p ON p.Id = d.PartnerId
            WHERE d.CompanyId = @CompanyId AND d.Number IS NOT NULL AND d.IsReversal = 0
              AND (@Statuses IS NULL OR d.[Status] IN (SELECT TRY_CAST([value] AS tinyint) FROM OPENJSON(@Statuses)))
              AND (@PartnerId IS NULL OR d.PartnerId = @PartnerId) AND (@WarehouseId IS NULL OR d.WarehouseId = @WarehouseId)
              AND (@CurrencyCode IS NULL OR d.CurrencyCode = @CurrencyCode)
            ORDER BY d.DocDate DESC, d.Id DESC;
        ELSE IF @Mode = 2
            SELECT d.Id AS DocumentId, l.Id AS LineId, d.[Status] AS DocumentStatus, l.QtyBase AS Qty,
                   v.Code + N' · ' + v.Name AS Label, u.Code AS Unit
            FROM sales.SalesDeliveryNote AS d
            JOIN sales.SalesDeliveryNoteLine AS l ON l.DeliveryNoteId = d.Id
            JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
            JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
            WHERE d.CompanyId = @CompanyId AND d.IsReversal = 0 AND d.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@Ids))
            ORDER BY d.Id, l.[LineNo];
        ELSE
            SELECT COUNT(*) AS Total FROM sales.SalesDeliveryNote WHERE TransactionTypeId = TRY_CAST(@Ids AS int);
        RETURN;
    END;

    IF @DocumentType = 4
    BEGIN
        -- Dispozitia de livrare (V4 3.1): sursa avizelor AV-DL; cantitatea liniei e cea pregatita, clientul e al fiecarei linii (antetul n-are client).
        IF @Mode = 1
            SELECT o.Id AS DocumentId, o.Number, o.DocDate, o.[Status], CAST(NULL AS int) AS PartnerId, CAST(NULL AS nvarchar(200)) AS PartnerName,
                   CAST(NULL AS char(3)) AS CurrencyCode
            FROM sales.DeliveryOrder AS o
            WHERE o.CompanyId = @CompanyId
              AND (@Statuses IS NULL OR o.[Status] IN (SELECT TRY_CAST([value] AS tinyint) FROM OPENJSON(@Statuses)))
              AND (@WarehouseId IS NULL OR o.WarehouseId = @WarehouseId)
              AND (@PartnerId IS NULL OR EXISTS (SELECT 1 FROM sales.DeliveryOrderLine AS l WHERE l.DeliveryOrderId = o.Id AND l.PartnerId = @PartnerId))
            ORDER BY o.PlannedDate DESC, o.Id DESC;
        ELSE IF @Mode = 2
            SELECT o.Id AS DocumentId, l.Id AS LineId, o.[Status] AS DocumentStatus, l.QtyPicked AS Qty, v.Code + N' · ' + v.Name AS Label,
                   u.Code AS Unit
            FROM sales.DeliveryOrder AS o
            JOIN sales.DeliveryOrderLine AS l ON l.DeliveryOrderId = o.Id
            JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
            JOIN core.Item AS i ON i.Id = v.ItemId
            JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
            WHERE o.CompanyId = @CompanyId AND o.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@Ids))
            ORDER BY o.Id, l.[LineNo];
        ELSE
            SELECT COUNT(*) AS Total FROM sales.DeliveryOrder WHERE TransactionTypeId = TRY_CAST(@Ids AS int);
        RETURN;
    END;

    IF @DocumentType = 5
    BEGIN
        -- Factura (V5): sursa pe antet a regularizarii avansului (FV-AV, FV-LIV, grupul SETTLE); lista si liniile vin cu avansul (V5.2).
        -- Liniile cu mijloc fix ale facturii FV-MF sunt sursa iesirii IMF-VZ (grupul DISPOSE, Mijloace fixe M5.3); lista ramane goala:
        -- iesirea se creeaza la validarea facturii, nu se preia manual.
        IF @Mode = 1
            SELECT i.Id AS DocumentId, i.Number, i.DocDate, i.[Status], i.PartnerId, p.Name AS PartnerName, i.CurrencyCode
            FROM sales.SalesInvoice AS i JOIN core.Partner AS p ON p.Id = i.PartnerId
            WHERE 1 = 0;
        ELSE IF @Mode = 2
            SELECT i.Id AS DocumentId, l.Id AS LineId, i.[Status] AS DocumentStatus, l.QtyBase AS Qty,
                   l.AssetInventoryNumber + N' · ' + ISNULL(l.ServiceText, N'') AS Label, u.Code AS Unit
            FROM sales.SalesInvoice AS i
            JOIN sales.SalesInvoiceLine AS l ON l.InvoiceId = i.Id AND l.AssetId IS NOT NULL
            JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
            WHERE i.CompanyId = @CompanyId AND i.IsReversal = 0 AND i.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@Ids))
            ORDER BY i.Id, l.[LineNo];
        ELSE
            SELECT COUNT(*) AS Total FROM sales.SalesInvoice WHERE TransactionTypeId = TRY_CAST(@Ids AS int);
        RETURN;
    END;

    IF @Mode = 1
        SELECT o.Id AS DocumentId, o.Number, o.DocDate, o.[Status], o.PartnerId, p.Name AS PartnerName, o.CurrencyCode
        FROM sales.SalesOrder AS o JOIN core.Partner AS p ON p.Id = o.PartnerId
        WHERE o.CompanyId = @CompanyId AND o.Number IS NOT NULL
          AND (@Statuses IS NULL OR o.[Status] IN (SELECT TRY_CAST([value] AS tinyint) FROM OPENJSON(@Statuses)))
          AND (@PartnerId IS NULL OR o.PartnerId = @PartnerId) AND (@WarehouseId IS NULL OR o.WarehouseId = @WarehouseId)
          AND (@CurrencyCode IS NULL OR o.CurrencyCode = @CurrencyCode)
          AND EXISTS (SELECT 1 FROM sales.SalesOrderLine AS l
                      LEFT JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = l.Id
                      WHERE l.SalesOrderId = o.Id AND l.LineKind = 1 AND l.ClosedQtyBase + ISNULL(dv.DeliveredQtyBase, 0) < l.QtyBase)
        ORDER BY o.DocDate DESC, o.Id DESC;
    ELSE IF @Mode = 2
        SELECT o.Id AS DocumentId, l.Id AS LineId, o.[Status] AS DocumentStatus, l.QtyBase - l.ClosedQtyBase + ISNULL(dv.ReversedQtyBase, 0) AS Qty,
               v.Code + N' · ' + v.Name AS Label, u.Code AS Unit
        FROM sales.SalesOrder AS o
        JOIN sales.SalesOrderLine AS l ON l.SalesOrderId = o.Id AND l.LineKind = 1
        LEFT JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = l.Id
        JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
        WHERE o.CompanyId = @CompanyId AND o.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@Ids))
        ORDER BY o.Id, l.[LineNo];
    ELSE
        SELECT COUNT(*) AS Total FROM sales.SalesOrder WHERE TransactionTypeId = TRY_CAST(@Ids AS int);
END;
