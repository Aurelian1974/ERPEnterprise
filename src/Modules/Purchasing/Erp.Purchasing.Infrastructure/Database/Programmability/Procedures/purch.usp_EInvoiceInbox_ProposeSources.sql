CREATE OR ALTER PROCEDURE purch.usp_EInvoiceInbox_ProposeSources
    @CompanyId int,
    @Id        bigint,
    @PartnerId int
AS
BEGIN
    -- Sursele propuse pentru liniile potrivite ale unui element (02.04, A5 4.1 pasul 4), in ordine: linia NIR-ului validat al furnizorului, cu aceeasi varianta si cantitate
    -- inca nefacturata (nici de facturile facute din NIR, nici de factura din care s-a facut NIR-ul, purch.fn_ReceiptLineToInvoice, R218), nestornata si nu de pe un
    -- NIR de stornare: intai NIR-ul cu avizul citat in DespatchReference (cheia numarului fara spatii si separatori), apoi cel mai recent din ultimele 60 de zile; altfel
    -- linia comenzii citate in OrderReference.
    -- Fiecare linie de NIR sau de comanda e propusa o singura data, deci se aleg perechile linie de factura - sursa, nu liniile pe rand: altfel o linie fara pereche exacta ar
    -- lua-o pe a alteia (R315). Avizul citat trece inaintea celorlalte NIR-uri, si cu alta cantitate; la fiecare din ele, perechea cu aceeasi cantitate inaintea celorlalte.
    -- Linia care are perechea exacta pe un NIR necitat (Keeps = 1) ia ultima cantitatea diferita de pe avizul citat, ca sa o ia intai linia care nu are. Apoi: documentul cel
    -- mai nou, diferenta cea mai mica de cantitate, varianta liniei inaintea celor unite cu ea (pot fi amandoua pe document), ordinea liniilor.
    -- Cantitatile se compara in unitatea de baza, ca la inregistrare: factorul UM-ului de pe articolul liniei; linia fara UM, in cel implicit (purch.fn_DefaultPurchaseUom).
    -- Intoarce LineId, SourceLineType, SourceDocumentId, SourceLineId.
    -- Linia cu minus (reducere, regularizare) nu factureaza marfa, deci nu primeste sursa (A5 4.7, R303).
    -- Cifrele (SP-29): purch.GoodsReceipt.[Status] 3 = NIR validat; purch.PurchaseOrder.[Status] 3 = confirmata, 4 = inchisa, 6 = trimisa furnizorului.
    -- NIR-ul validat si comanda inchisa raman pe furnizorul unit cu altul (purch.usp_Partner_Merge), deci sursele sunt ale intregului grup (core.fn_PartnerMembers,
    -- NUCLEU §7, R313): altfel marfa lor ar parea neprimita. La fel raman pe articolul unit cu altul (purch.usp_Item_Merge), deci articolul liniei se cauta si pe cele unite
    -- cu el (purch.fn_VariantMembers, R315), numai cu aceeasi unitate de baza: cantitatea liniei se ia din sursa in unitatea de baza.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Despatch nvarchar(60), @Order nvarchar(60), @IssueDate date;
    SELECT @Despatch = UPPER(REPLACE(REPLACE(REPLACE(REPLACE(DespatchReference, N' ', N''), N'-', N''), N'/', N''), N'.', N'')),
           @Order = UPPER(REPLACE(REPLACE(OrderReference, N' ', N''), N'-', N'')), @IssueDate = IssueDate
    FROM purch.EInvoiceInboxItem WHERE Id = @Id AND CompanyId = @CompanyId;

    DECLARE @Members TABLE (PartnerId int PRIMARY KEY);
    INSERT INTO @Members (PartnerId) SELECT PartnerId FROM core.fn_PartnerMembers(@PartnerId);

    -- Liniile care pot avea sursa, cu cantitatea in unitatea de baza.
    DECLARE @Lines TABLE (Id bigint NOT NULL PRIMARY KEY, ItemVariantId int NOT NULL, QtyBase decimal(38,6) NOT NULL);
    INSERT INTO @Lines (Id, ItemVariantId, QtyBase)
    SELECT l.Id, l.ItemVariantId, l.Qty * ISNULL(u.FactorToBase, 1)
    FROM purch.EInvoiceInboxLine AS l
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    CROSS APPLY purch.fn_DefaultPurchaseUom(@CompanyId, @PartnerId, l.ItemVariantId) AS du
    LEFT JOIN core.v_ItemUom AS u ON u.ItemId = v.ItemId AND u.UomId = ISNULL(l.UomId, du.UomId)
    WHERE l.ItemId = @Id AND l.Qty > 0 AND l.NetAmount >= 0;

    DECLARE @Goods TABLE (ItemVariantId int NOT NULL, MemberId int NOT NULL, PRIMARY KEY (ItemVariantId, MemberId));
    INSERT INTO @Goods (ItemVariantId, MemberId)
    SELECT l.ItemVariantId, m.ItemVariantId
    FROM (SELECT DISTINCT ItemVariantId FROM @Lines) AS l
    CROSS APPLY purch.fn_VariantMembers(l.ItemVariantId) AS m
    WHERE m.SameBase = 1;

    -- Rank1: NIR-ul cu avizul citat: 0 = aceeasi cantitate, 1 = alta; celelalte NIR-uri: 2 = aceeasi cantitate, 3 = alta; 4 = comanda citata.
    DECLARE @Candidates TABLE (InboxLineId bigint, SourceLineType varchar(40), SourceDocumentId bigint, SourceLineId bigint, Rank1 int, Rank2 bigint,
                                QtyGap decimal(38,6), IsMerged bit);

    INSERT INTO @Candidates
    SELECT l.Id, 'Purchasing.GoodsReceipt', r.Id, gl.Id,
           CASE WHEN UPPER(REPLACE(REPLACE(REPLACE(REPLACE(r.SupplierDocNo, N' ', N''), N'-', N''), N'/', N''), N'.', N'')) = @Despatch THEN 0 ELSE 2 END
           + CASE WHEN gap.Qty < 0.000001 THEN 0 ELSE 1 END,
           -DATEDIFF(DAY, '20000101', r.ReceiptDate) * 100000 - r.Id, gap.Qty, CASE WHEN v.MemberId = l.ItemVariantId THEN 0 ELSE 1 END
    FROM @Lines AS l
    JOIN @Goods AS v ON v.ItemVariantId = l.ItemVariantId
    JOIN purch.GoodsReceiptLine AS gl ON gl.ItemVariantId = v.MemberId
    JOIN purch.GoodsReceipt AS r ON r.Id = gl.ReceiptId AND r.CompanyId = @CompanyId AND r.PartnerId IN (SELECT PartnerId FROM @Members) AND r.[Status] = 3
                                 AND r.IsReversal = 0 AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS rv WHERE rv.ReversalOfLineId = gl.Id)
    CROSS APPLY purch.fn_ReceiptLineToInvoice(@CompanyId, gl.Id) AS rest
    CROSS APPLY (SELECT ABS(rest.Qty - l.QtyBase) AS Qty) AS gap
    WHERE rest.Qty > 0
      AND (r.ReceiptDate >= DATEADD(DAY, -60, @IssueDate) OR (@Despatch IS NOT NULL
           AND UPPER(REPLACE(REPLACE(REPLACE(REPLACE(r.SupplierDocNo, N' ', N''), N'-', N''), N'/', N''), N'.', N'')) = @Despatch));

    INSERT INTO @Candidates
    SELECT l.Id, 'Purchasing.PurchaseOrder', o.Id, ol.Id, 4, -o.Id, ABS(ol.QtyBase - l.QtyBase), CASE WHEN v.MemberId = l.ItemVariantId THEN 0 ELSE 1 END
    FROM @Lines AS l
    JOIN @Goods AS v ON v.ItemVariantId = l.ItemVariantId
    JOIN purch.PurchaseOrderLine AS ol ON ol.ItemVariantId = v.MemberId
    JOIN purch.PurchaseOrder AS o ON o.Id = ol.OrderId AND o.CompanyId = @CompanyId AND o.PartnerId IN (SELECT PartnerId FROM @Members) AND o.[Status] IN (3, 4, 6)
    WHERE @Order IS NOT NULL
      AND UPPER(REPLACE(REPLACE(o.Number, N' ', N''), N'-', N'')) = @Order
      AND NOT EXISTS (SELECT 1 FROM @Candidates AS c WHERE c.InboxLineId = l.Id);

    DECLARE @Pairs TABLE (Ord int NOT NULL PRIMARY KEY, InboxLineId bigint NOT NULL, SourceLineType varchar(40) NOT NULL, SourceDocumentId bigint NOT NULL,
                           SourceLineId bigint NOT NULL);
    INSERT INTO @Pairs (Ord, InboxLineId, SourceLineType, SourceDocumentId, SourceLineId)
    SELECT ROW_NUMBER() OVER (ORDER BY c.Rank1, CASE WHEN c.Rank1 = 1 THEN k.Keeps ELSE 0 END, c.Rank2, c.QtyGap, c.IsMerged, c.InboxLineId, c.SourceLineId),
           c.InboxLineId, c.SourceLineType, c.SourceDocumentId, c.SourceLineId
    FROM @Candidates AS c
    -- Liniile cu aceeasi cantitate au aceleasi surse exacte (SameQty = prima dintre ele): cele dintai le iau pe cele de pe avizul citat, urmatoarele pe cele necitate.
    JOIN (SELECT x.InboxLineId, CASE WHEN x.LineNumber > x.CitedCount AND x.LineNumber <= x.CitedCount + x.OtherCount THEN 1 ELSE 0 END AS Keeps
          FROM (SELECT e.InboxLineId, e.CitedCount, e.OtherCount, ROW_NUMBER() OVER (PARTITION BY e.SameQty ORDER BY e.InboxLineId) AS LineNumber
                FROM (SELECT InboxLineId, COUNT(CASE WHEN Rank1 = 0 THEN 1 END) AS CitedCount, COUNT(CASE WHEN Rank1 = 2 THEN 1 END) AS OtherCount,
                             MIN(CASE WHEN Rank1 IN (0, 2) THEN SourceLineId END) AS SameQty
                      FROM @Candidates GROUP BY InboxLineId) AS e) AS x) AS k ON k.InboxLineId = c.InboxLineId;

    -- SP-08, exceptie: fiecare pereche aleasa scoate linia si sursa ei dintre cele ramase, deci alegerea urmatoare depinde de ea; cel mult un pas pe linie de factura.
    DECLARE @Chosen TABLE (InboxLineId bigint NOT NULL PRIMARY KEY, SourceLineType varchar(40) NOT NULL, SourceDocumentId bigint NOT NULL, SourceLineId bigint NOT NULL);
    DECLARE @LineId bigint, @SourceType varchar(40), @DocumentId bigint, @SourceLineId bigint;
    WHILE EXISTS (SELECT 1 FROM @Pairs)
    BEGIN
        SELECT TOP (1) @LineId = InboxLineId, @SourceType = SourceLineType, @DocumentId = SourceDocumentId, @SourceLineId = SourceLineId FROM @Pairs ORDER BY Ord;
        INSERT INTO @Chosen (InboxLineId, SourceLineType, SourceDocumentId, SourceLineId) VALUES (@LineId, @SourceType, @DocumentId, @SourceLineId);
        DELETE FROM @Pairs WHERE InboxLineId = @LineId OR (SourceLineType = @SourceType AND SourceLineId = @SourceLineId);
    END;

    SELECT InboxLineId AS LineId, SourceLineType, SourceDocumentId, SourceLineId FROM @Chosen ORDER BY InboxLineId;
END;
