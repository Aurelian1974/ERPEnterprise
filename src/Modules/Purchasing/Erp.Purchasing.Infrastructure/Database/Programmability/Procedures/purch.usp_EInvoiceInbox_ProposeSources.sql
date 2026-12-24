CREATE OR ALTER PROCEDURE purch.usp_EInvoiceInbox_ProposeSources
    @CompanyId int,
    @Id        bigint,
    @PartnerId int
AS
BEGIN
    -- Sursele propuse pentru liniile potrivite ale unui element (02.04, A5 4.1 pasul 4), in ordine: linia NIR-ului validat al furnizorului, cu aceeasi varianta si cantitate
    -- inca nefacturata, intai NIR-ul cu avizul citat in DespatchReference (cheia numarului fara spatii si separatori), apoi cel mai recent din ultimele 60 de zile; altfel
    -- linia comenzii citate in OrderReference. Fiecare linie de NIR sau de comanda e propusa o singura data. Intoarce LineId, SourceLineType, SourceDocumentId, SourceLineId.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Despatch nvarchar(60), @Order nvarchar(60), @IssueDate date;
    SELECT @Despatch = UPPER(REPLACE(REPLACE(REPLACE(REPLACE(DespatchReference, N' ', N''), N'-', N''), N'/', N''), N'.', N'')),
           @Order = UPPER(REPLACE(REPLACE(OrderReference, N' ', N''), N'-', N'')), @IssueDate = IssueDate
    FROM purch.EInvoiceInboxItem WHERE Id = @Id AND CompanyId = @CompanyId;

    DECLARE @Candidates TABLE (InboxLineId bigint, SourceLineType varchar(40), SourceDocumentId bigint, SourceLineId bigint, Rank1 int, Rank2 bigint);

    INSERT INTO @Candidates
    SELECT l.Id, 'Purchasing.GoodsReceipt', r.Id, gl.Id,
           CASE WHEN @Despatch IS NOT NULL AND UPPER(REPLACE(REPLACE(REPLACE(REPLACE(r.SupplierDocNo, N' ', N''), N'-', N''), N'/', N''), N'.', N'')) = @Despatch THEN 0
                WHEN ABS(gl.AcceptedQtyBase - ISNULL(inv.Qty, 0) - ABS(l.Qty) * CASE WHEN l.UomId = gl.UomId THEN gl.UomFactor ELSE 1 END) < 0.000001 THEN 1 ELSE 2 END,
           -DATEDIFF(DAY, '20000101', r.ReceiptDate) * 100000 - r.Id
    FROM purch.EInvoiceInboxLine AS l
    JOIN purch.GoodsReceiptLine AS gl ON gl.ItemVariantId = l.ItemVariantId
    JOIN purch.GoodsReceipt AS r ON r.Id = gl.ReceiptId AND r.CompanyId = @CompanyId AND r.PartnerId = @PartnerId AND r.[Status] = 3
    OUTER APPLY (SELECT SUM(o.QtyBase) AS Qty FROM purch.SupplierInvoiceLine AS o JOIN purch.SupplierInvoice AS oi ON oi.Id = o.InvoiceId
                 WHERE o.SourceDocumentType = 'Purchasing.GoodsReceipt' AND o.SourceLineId = gl.Id AND oi.[Status] IN (1, 2, 3) AND oi.DocKind = 1) AS inv
    WHERE l.ItemId = @Id AND l.ItemVariantId IS NOT NULL AND gl.AcceptedQtyBase - ISNULL(inv.Qty, 0) > 0
      AND (r.ReceiptDate >= DATEADD(DAY, -60, @IssueDate) OR (@Despatch IS NOT NULL
           AND UPPER(REPLACE(REPLACE(REPLACE(REPLACE(r.SupplierDocNo, N' ', N''), N'-', N''), N'/', N''), N'.', N'')) = @Despatch));

    INSERT INTO @Candidates
    SELECT l.Id, 'Purchasing.PurchaseOrder', o.Id, ol.Id, 3, -o.Id
    FROM purch.EInvoiceInboxLine AS l
    JOIN purch.PurchaseOrderLine AS ol ON ol.ItemVariantId = l.ItemVariantId
    JOIN purch.PurchaseOrder AS o ON o.Id = ol.OrderId AND o.CompanyId = @CompanyId AND o.PartnerId = @PartnerId AND o.[Status] IN (3, 4, 6)
    WHERE l.ItemId = @Id AND l.ItemVariantId IS NOT NULL AND @Order IS NOT NULL
      AND UPPER(REPLACE(REPLACE(o.Number, N' ', N''), N'-', N'')) = @Order
      AND NOT EXISTS (SELECT 1 FROM @Candidates AS c WHERE c.InboxLineId = l.Id);

    -- Alegerea pe rand, linie cu linie, fara sa propuna aceeasi sursa de doua ori.
    DECLARE @Chosen TABLE (InboxLineId bigint PRIMARY KEY, SourceLineType varchar(40), SourceDocumentId bigint, SourceLineId bigint);
    DECLARE @LineId bigint = (SELECT MIN(InboxLineId) FROM @Candidates);
    WHILE @LineId IS NOT NULL
    BEGIN
        INSERT INTO @Chosen
        SELECT TOP (1) c.InboxLineId, c.SourceLineType, c.SourceDocumentId, c.SourceLineId
        FROM @Candidates AS c
        WHERE c.InboxLineId = @LineId
          AND NOT EXISTS (SELECT 1 FROM @Chosen AS x WHERE x.SourceLineType = c.SourceLineType AND x.SourceLineId = c.SourceLineId)
        ORDER BY c.Rank1, c.Rank2;
        SET @LineId = (SELECT MIN(InboxLineId) FROM @Candidates WHERE InboxLineId > @LineId);
    END;

    SELECT InboxLineId AS LineId, SourceLineType, SourceDocumentId, SourceLineId FROM @Chosen ORDER BY InboxLineId;
END;
