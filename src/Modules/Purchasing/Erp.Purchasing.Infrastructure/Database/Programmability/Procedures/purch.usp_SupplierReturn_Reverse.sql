CREATE OR ALTER PROCEDURE purch.usp_SupplierReturn_Reverse
    @CompanyId    int,
    @Id           bigint,
    @Number       nvarchar(30),
    @ReversalDate date,
    @Today        date,
    @Reason       nvarchar(500),
    @ActorId      int
AS
BEGIN
    -- Stornarea returului la furnizor validat (02.04, A4 4.11; R216), intreg: un retur nou, validat, cu numarul dat (seria RT) si ReversalOfId spre original, cu aceleasi
    -- linii (numarul, cantitatile pozitive, pretul, costul), fara linia de NIR; originalul trece in starea 4. Stocul (IStockLedger.ReverseAsync), dezactivarea legaturilor
    -- RETURN si evenimentul sunt ale handlerului, in aceeasi tranzactie (NET-07); fara tranzactie: 53016 (SP-03).
    -- Retur lipsa: 53017; care nu e validat sau e el insusi o stornare: 53016; fara motiv: 53320; data in viitor sau inaintea returului: 53315; cu nota de credit
    -- (FS-RT) validata sau in ciorna: 53324, cu nota de stornat ori de anulat intai (documentele sunt deja blocate de purch.usp_PurchaseDocument_Lock). Tot 53324 cand
    -- nota altui retur al aceleiasi linii de NIR a creditat marfa facturata returnata cu acesta: fara el, nota ar scadea de pe 408 marfa nefacturata.
    -- Cifrele (SP-29): SupplierReturn.[Status] 3 = validat, 4 = stornat; SupplierInvoice.[Status] 3 = validata, DocKind 3 = nota de credit, IsInternalReversal 0 = nota
    -- primita de la furnizor; core.DocumentLink.State 1 = legatura in ciorna, 2 = activa; ExpectCreditNote 0 = nu se asteapta nota de credit.
    -- Intoarce Id-ul si versiunea stornarii, iar pe al doilea set perechile de linii (linia originalului, linia stornarii).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 53016, N'purch.usp_SupplierReturn_Reverse se apelează doar în tranzacție.', 1;

    DECLARE @Status tinyint, @ReversalOfId bigint, @ReturnDate date;
    SELECT @Status = [Status], @ReversalOfId = ReversalOfId, @ReturnDate = ReturnDate
    FROM purch.SupplierReturn WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Returul nu există.', 1;
    IF @Status <> 3 OR @ReversalOfId IS NOT NULL
        THROW 53016, N'Se stornează doar un retur validat, care nu e el însuși o stornare.', 1;
    SET @Reason = NULLIF(LTRIM(RTRIM(@Reason)), N'');
    IF @Reason IS NULL
        THROW 53320, N'Stornarea returului cere un motiv.', 1;
    IF @ReversalDate > @Today OR @ReversalDate < @ReturnDate
        THROW 53315, N'Data stornării nu poate fi în viitor sau înaintea datei returului.', 1;

    DECLARE @NoteStatus tinyint, @NoteNumber nvarchar(60);
    SELECT TOP (1) @NoteStatus = n.[Status], @NoteNumber = COALESCE(n.Number, NULLIF(n.SupplierDocNo, N''), CONCAT(N'#', n.Id))
    FROM core.DocumentLink AS d
    JOIN purch.SupplierInvoice AS n ON n.Id = d.DestDocumentId AND n.CompanyId = @CompanyId
    WHERE d.SourceDocumentType = 'Purchasing.SupplierReturn' AND d.SourceDocumentId = @Id AND d.CompanyId = @CompanyId AND d.ConsumptionGroup = 'CREDIT' AND d.State IN (1, 2)
    ORDER BY d.State DESC, n.Id;
    IF @NoteNumber IS NOT NULL
    BEGIN
        DECLARE @NoteMessage nvarchar(2048) = core.fn_ThrowMessage(CASE WHEN @NoteStatus = 3
            THEN CONCAT(N'Returul are nota de credit ', @NoteNumber, N' validată; stornați întâi nota de credit ', @NoteNumber, N'.')
            ELSE CONCAT(N'Returul are nota de credit ', @NoteNumber, N' în ciornă; anulați întâi ciorna.') END);
        THROW 53324, @NoteMessage, 1;
    END;

    DECLARE @HeldNote nvarchar(60), @HeldReturn nvarchar(30);
    SELECT TOP (1) @HeldNote = COALESCE(n.Number, n.SupplierDocNo), @HeldReturn = xr.Number
    FROM (SELECT DISTINCT l.SourceReceiptLineId AS ReceiptLineId FROM purch.SupplierReturnLine AS l WHERE l.ReturnId = @Id AND l.SourceReceiptLineId IS NOT NULL) AS g
    CROSS APPLY purch.fn_ReturnCreditQuota(@CompanyId, g.ReceiptLineId, @Id, NULL) AS q
    JOIN purch.SupplierReturnLine AS x ON x.SourceReceiptLineId = g.ReceiptLineId
    JOIN purch.SupplierReturn AS xr ON xr.Id = x.ReturnId AND xr.CompanyId = @CompanyId AND xr.[Status] = 3
    JOIN purch.SupplierInvoiceLine AS nl ON nl.SourceDocumentType = 'Purchasing.SupplierReturn' AND nl.SourceLineId = x.Id
    JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId AND n.CompanyId = @CompanyId AND n.DocKind = 3 AND n.IsInternalReversal = 0 AND n.[Status] = 3
    WHERE q.CreditedQty > q.QuotaQty
    ORDER BY n.Id DESC;
    IF @HeldNote IS NOT NULL
    BEGIN
        DECLARE @HeldMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Marfa facturată din acest retur a fost creditată cu nota ', @HeldNote, N', făcută din returul ',
            @HeldReturn, N'; stornați întâi nota de credit ', @HeldNote, N'.'));
        THROW 53324, @HeldMessage, 1;
    END;

    INSERT INTO purch.SupplierReturn (CompanyId, Number, TransactionTypeId, PartnerId, DepotId, WarehouseId, ReturnDate, CurrencyCode, ExchangeRate, Reason,
        ExpectCreditNote, [Status], NetAmount, NetAmountRon, VatAmountRon, CostAmountRon, ValidatedAt, ValidatedBy, CreatedBy, ReversalOfId)
    SELECT CompanyId, @Number, TransactionTypeId, PartnerId, DepotId, WarehouseId, @ReversalDate, CurrencyCode, ExchangeRate, @Reason, 0, 3, NetAmount, NetAmountRon,
           VatAmountRon, CostAmountRon, SYSUTCDATETIME(), @ActorId, @ActorId, Id
    FROM purch.SupplierReturn WHERE Id = @Id;
    DECLARE @ReversalId bigint = SCOPE_IDENTITY();

    INSERT INTO purch.SupplierReturnLine (ReturnId, LineNumber, ItemVariantId, UomId, UomFactor, Qty, QtyBase, LotId, LotCode, SerialId, SerialNo, UnitPrice, DiscountPct,
        VatRateId, NetAmount, NetAmountRon, VatAmountRon, UnitCostRon, CostAmountRon, CostCenterId, ProjectId)
    SELECT @ReversalId, LineNumber, ItemVariantId, UomId, UomFactor, Qty, QtyBase, LotId, LotCode, SerialId, SerialNo, UnitPrice, DiscountPct, VatRateId, NetAmount,
           NetAmountRon, VatAmountRon, UnitCostRon, CostAmountRon, CostCenterId, ProjectId
    FROM purch.SupplierReturnLine WHERE ReturnId = @Id;

    UPDATE purch.SupplierReturn SET [Status] = 4, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @Id;

    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierReturn', @DocumentId = @Id,
        @FromStatus = 3, @ToStatus = 4, @Reason = @Reason, @UserId = @ActorId;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierReturn', @DocumentId = @ReversalId,
        @FromStatus = NULL, @ToStatus = 3, @Reason = @Reason, @UserId = @ActorId;

    SELECT Id, RowVersion FROM purch.SupplierReturn WHERE Id = @ReversalId;
    SELECT o.Id AS OldLineId, n.Id AS NewLineId
    FROM purch.SupplierReturnLine AS n JOIN purch.SupplierReturnLine AS o ON o.ReturnId = @Id AND o.LineNumber = n.LineNumber
    WHERE n.ReturnId = @ReversalId;
END;
