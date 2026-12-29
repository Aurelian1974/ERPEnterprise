CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_Reverse
    @CompanyId      int,
    @Id             bigint,
    @Number         nvarchar(30),
    @AccountingDate date,
    @Reason         nvarchar(500) = NULL,
    @ActorId        int
AS
BEGIN
    -- Stornarea interna a facturii de furnizor (02.04, A5 4.11): un document DocKind 3, IsInternalReversal 1, validat cu numarul dat (seria FS), cu liniile, TVA-ul pe cote,
    -- scadentele si repartizarile cu minus (aceleasi surse, pentru contarea in oglinda), la data contabila data; factura sursa trece in starea 4 (stornata). Legaturile si
    -- evenimentul sunt ale handlerului (SP-03). Factura care nu e validata sau e deja o stornare: 53403; lipsa: 53017. Intoarce Id-ul stornarii.
    -- Factura cu o nota de credit din ea (FS-FF) validata nu se storneaza: intai se storneaza nota (53421, A5 4.11, R210). Verificarea se face pe randul facturii
    -- blocat aici; stornarea facturii si validarea notei iau intai aceeasi blocare (purch.usp_PurchaseDocument_Lock), deci din cele doua trece una singura. Nota in ciorna nu opreste stornarea.
    -- Cifrele: [Status] 1 ciorna, 2 in aprobare, 3 validata, 4 stornata, 9 anulata; DocKind 1 factura, 2 avans, 3 nota de credit; IsInternalReversal 1 = stornarea
    -- interna (documentul creat aici), 0 = nota de credit primita de la furnizor; MatchStatus 0 = fara surse de potrivit; ApprovalStatus 0 = aprobarea nu e ceruta.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Internal bit, @DocDate date;
    SELECT @Status = [Status], @Internal = IsInternalReversal, @DocDate = DocumentDate
    FROM purch.SupplierInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Factura nu există.', 1;
    IF @Status <> 3 OR @Internal = 1
        THROW 53403, N'Se stornează doar o factură validată, o singură dată.', 1;
    DECLARE @CreditNote nvarchar(30) = (
        SELECT TOP (1) n.Number
        FROM purch.SupplierInvoiceLine AS s
        JOIN purch.SupplierInvoiceLine AS nl ON nl.SourceDocumentType = 'Purchasing.SupplierInvoice' AND nl.SourceLineId = s.Id
        JOIN purch.SupplierInvoice AS n ON n.Id = nl.InvoiceId AND n.CompanyId = @CompanyId AND n.DocKind = 3 AND n.IsInternalReversal = 0 AND n.[Status] = 3
        WHERE s.InvoiceId = @Id
        ORDER BY n.Id);
    IF @CreditNote IS NOT NULL
    BEGIN
        DECLARE @CreditMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Factura are nota de credit ', @CreditNote, N' validată; stornați întâi nota de credit ', @CreditNote,
            N'.'));
        THROW 53421, @CreditMessage, 1;
    END;
    IF @AccountingDate < @DocDate
        THROW 53416, N'Data contabilă nu poate fi înaintea datei facturii.', 1;

    SET @Reason = NULLIF(LTRIM(RTRIM(@Reason)), N'');
    INSERT INTO purch.SupplierInvoice (CompanyId, DocKind, Number, TransactionTypeId, PartnerId, SupplierDocNo, DocumentDate, ReceivedDate, AccountingDate, CurrencyCode,
        ExchangeRate, ExchangeRateDate, IsVatOnCollection, IsReverseCharge, EInvoiceStatus, EInvoiceIndexNo, ReversedInvoiceId, IsInternalReversal, MatchStatus, ApprovalStatus,
        [Status], NetAmount, VatAmount, TotalAmount, NetAmountRon, VatAmountRon, TotalAmountRon, CostCenterId, ProjectId, WarehouseId, Notes, ValidatedAt, ValidatedBy, CreatedBy)
    SELECT CompanyId, 3, @Number, TransactionTypeId, PartnerId, SupplierDocNo, DocumentDate, ReceivedDate, @AccountingDate, CurrencyCode, ExchangeRate, ExchangeRateDate,
           IsVatOnCollection, IsReverseCharge, EInvoiceStatus, EInvoiceIndexNo, Id, 1, 0, 0, 3, -NetAmount, -VatAmount, -TotalAmount, -NetAmountRon, -VatAmountRon,
           -TotalAmountRon, CostCenterId, ProjectId, WarehouseId, COALESCE(@Reason, N'Stornare internă'), SYSUTCDATETIME(), @ActorId, @ActorId
    FROM purch.SupplierInvoice WHERE Id = @Id;
    DECLARE @ReversalId bigint = SCOPE_IDENTITY();

    DECLARE @LineMap TABLE (SourceLineId bigint PRIMARY KEY, NewLineId bigint);
    MERGE purch.SupplierInvoiceLine AS target
    USING (SELECT * FROM purch.SupplierInvoiceLine WHERE InvoiceId = @Id) AS l
    ON 1 = 0
    WHEN NOT MATCHED THEN
        INSERT (InvoiceId, LineNumber, LineKind, ItemVariantId, UomId, UomFactor, Qty, QtyBase, UnitPrice, DiscountPct, NetAmount, NetAmountRon, VatRateId, VatOperationType,
            DeductiblePct, VatAmount, VatAmountRon, ReceiptVatAmountRon, CostCenterId, ProjectId, SourceDocumentType, SourceDocumentId, SourceLineId, AdvanceInvoiceId, Notes,
            NonStockAssetKind, ReceiptNetAmountRon)
        VALUES (@ReversalId, l.LineNumber, l.LineKind, l.ItemVariantId, l.UomId, l.UomFactor, -l.Qty, -l.QtyBase, l.UnitPrice, l.DiscountPct, -l.NetAmount, -l.NetAmountRon,
            l.VatRateId, l.VatOperationType, l.DeductiblePct, -l.VatAmount, -l.VatAmountRon, -l.ReceiptVatAmountRon, l.CostCenterId, l.ProjectId, l.SourceDocumentType,
            l.SourceDocumentId, l.SourceLineId, l.AdvanceInvoiceId, l.Notes, l.NonStockAssetKind, -l.ReceiptNetAmountRon)
    OUTPUT l.Id, inserted.Id INTO @LineMap (SourceLineId, NewLineId);

    INSERT INTO purch.SupplierInvoiceVat (InvoiceId, VatRateId, VatOperationType, BaseAmount, VatCalculated, VatDocument, VatAmount)
    SELECT @ReversalId, VatRateId, VatOperationType, -BaseAmount, -VatCalculated, -VatDocument, -VatAmount FROM purch.SupplierInvoiceVat WHERE InvoiceId = @Id;

    INSERT INTO purch.SupplierInvoiceSchedule (InvoiceId, Seq, DueDate, Amount)
    SELECT @ReversalId, Seq, DueDate, -Amount FROM purch.SupplierInvoiceSchedule WHERE InvoiceId = @Id;

    INSERT INTO purch.SupplierInvoiceLineSplit (LineId, CostCenterId, ProjectId, Pct, Amount, AmountRon)
    SELECT m.NewLineId, s.CostCenterId, s.ProjectId, s.Pct, -s.Amount, -s.AmountRon
    FROM purch.SupplierInvoiceLineSplit AS s JOIN @LineMap AS m ON m.SourceLineId = s.LineId;

    UPDATE purch.SupplierInvoice SET [Status] = 4, PaymentBlockReason = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @Id;

    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierInvoice', @DocumentId = @Id,
        @FromStatus = 3, @ToStatus = 4, @Reason = @Reason, @UserId = @ActorId;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierCreditNote', @DocumentId = @ReversalId,
        @FromStatus = NULL, @ToStatus = 3, @Reason = @Reason, @UserId = @ActorId;

    SELECT @ReversalId;
END;
