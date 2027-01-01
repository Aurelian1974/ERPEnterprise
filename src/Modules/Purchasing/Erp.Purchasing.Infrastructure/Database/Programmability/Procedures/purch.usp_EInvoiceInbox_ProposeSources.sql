CREATE OR ALTER PROCEDURE purch.usp_EInvoiceInbox_ProposeSources
    @CompanyId int,
    @Id        bigint,
    @PartnerId int
AS
BEGIN
    -- Sursele propuse pentru liniile potrivite ale unui element (02.04, A5 4.1 pasul 4), in ordine: linia NIR-ului validat al furnizorului, cu aceeasi varianta si cantitate
    -- inca nefacturata (nici de facturile facute din NIR, nici de factura din care s-a facut NIR-ul, purch.fn_ReceiptLineInvoicedBefore, R218), nestornata si nu de pe un
    -- NIR de stornare: intai NIR-ul cu avizul citat in DespatchReference (cheia numarului fara spatii si separatori), apoi cel mai recent din ultimele 60 de zile; altfel
    -- linia comenzii citate in OrderReference. Fiecare linie de NIR sau de comanda e propusa o singura data. Intoarce LineId, SourceLineType, SourceDocumentId, SourceLineId.
    -- Linia cu minus (reducere, regularizare) nu factureaza marfa, deci nu primeste sursa (A5 4.7, R303).
    -- Linia de factura eliberata de o nota de credit „se refactureaza” validata nu mai ocupa NIR-ul (A5 4.11, R210): nota e DocKind 3 (nota de credit),
    -- IsInternalReversal 0 (primita de la furnizor), [Status] 3 (validata), CreditReason 2 (se refactureaza).
    -- Celelalte cifre: purch.GoodsReceipt.[Status] 3 = NIR validat; facturile care ocupa NIR-ul: purch.SupplierInvoice.[Status] 1 = ciorna, 2 = in aprobare,
    -- 3 = validata si DocKind 1 = factura (nu avans, nu nota de credit); purch.PurchaseOrder.[Status] 3 = confirmata, 4 = inchisa, 6 = trimisa furnizorului.
    -- NIR-ul validat si comanda inchisa raman pe furnizorul unit cu altul (purch.usp_Partner_Merge), deci sursele sunt ale intregului grup (core.fn_PartnerMembers,
    -- NUCLEU §7, R313): altfel marfa lor ar parea neprimita.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Despatch nvarchar(60), @Order nvarchar(60), @IssueDate date;
    SELECT @Despatch = UPPER(REPLACE(REPLACE(REPLACE(REPLACE(DespatchReference, N' ', N''), N'-', N''), N'/', N''), N'.', N'')),
           @Order = UPPER(REPLACE(REPLACE(OrderReference, N' ', N''), N'-', N'')), @IssueDate = IssueDate
    FROM purch.EInvoiceInboxItem WHERE Id = @Id AND CompanyId = @CompanyId;

    DECLARE @Members TABLE (PartnerId int PRIMARY KEY);
    INSERT INTO @Members (PartnerId) SELECT PartnerId FROM core.fn_PartnerMembers(@PartnerId);

    DECLARE @Candidates TABLE (InboxLineId bigint, SourceLineType varchar(40), SourceDocumentId bigint, SourceLineId bigint, Rank1 int, Rank2 bigint);

    INSERT INTO @Candidates
    SELECT l.Id, 'Purchasing.GoodsReceipt', r.Id, gl.Id,
           CASE WHEN @Despatch IS NOT NULL AND UPPER(REPLACE(REPLACE(REPLACE(REPLACE(r.SupplierDocNo, N' ', N''), N'-', N''), N'/', N''), N'.', N'')) = @Despatch THEN 0
                WHEN ABS(gl.AcceptedQtyBase - ISNULL(inv.Qty, 0) - b.CoveredQty - l.Qty * CASE WHEN l.UomId = gl.UomId THEN gl.UomFactor ELSE 1 END) < 0.000001 THEN 1
                ELSE 2 END,
           -DATEDIFF(DAY, '20000101', r.ReceiptDate) * 100000 - r.Id
    FROM purch.EInvoiceInboxLine AS l
    JOIN purch.GoodsReceiptLine AS gl ON gl.ItemVariantId = l.ItemVariantId
    JOIN purch.GoodsReceipt AS r ON r.Id = gl.ReceiptId AND r.CompanyId = @CompanyId AND r.PartnerId IN (SELECT PartnerId FROM @Members) AND r.[Status] = 3
                                 AND r.IsReversal = 0 AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS rv WHERE rv.ReversalOfLineId = gl.Id)
    OUTER APPLY (SELECT SUM(o.QtyBase) AS Qty FROM purch.SupplierInvoiceLine AS o JOIN purch.SupplierInvoice AS oi ON oi.Id = o.InvoiceId
                 WHERE o.SourceDocumentType = 'Purchasing.GoodsReceipt' AND o.SourceLineId = gl.Id AND oi.[Status] IN (1, 2, 3) AND oi.DocKind = 1
                   AND NOT EXISTS (SELECT 1 FROM purch.SupplierInvoiceLine AS nl JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId
                                   WHERE nl.SourceDocumentType = 'Purchasing.SupplierInvoice' AND nl.SourceLineId = o.Id
                                     AND n.DocKind = 3 AND n.IsInternalReversal = 0 AND n.[Status] = 3 AND n.CreditReason = 2)) AS inv
    CROSS APPLY purch.fn_ReceiptLineInvoicedBefore(@CompanyId, gl.Id) AS b
    WHERE l.ItemId = @Id AND l.ItemVariantId IS NOT NULL AND l.Qty > 0 AND l.NetAmount >= 0 AND gl.AcceptedQtyBase - ISNULL(inv.Qty, 0) - b.CoveredQty > 0
      AND (r.ReceiptDate >= DATEADD(DAY, -60, @IssueDate) OR (@Despatch IS NOT NULL
           AND UPPER(REPLACE(REPLACE(REPLACE(REPLACE(r.SupplierDocNo, N' ', N''), N'-', N''), N'/', N''), N'.', N'')) = @Despatch));

    INSERT INTO @Candidates
    SELECT l.Id, 'Purchasing.PurchaseOrder', o.Id, ol.Id, 3, -o.Id
    FROM purch.EInvoiceInboxLine AS l
    JOIN purch.PurchaseOrderLine AS ol ON ol.ItemVariantId = l.ItemVariantId
    JOIN purch.PurchaseOrder AS o ON o.Id = ol.OrderId AND o.CompanyId = @CompanyId AND o.PartnerId IN (SELECT PartnerId FROM @Members) AND o.[Status] IN (3, 4, 6)
    WHERE l.ItemId = @Id AND l.ItemVariantId IS NOT NULL AND l.Qty > 0 AND l.NetAmount >= 0 AND @Order IS NOT NULL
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
