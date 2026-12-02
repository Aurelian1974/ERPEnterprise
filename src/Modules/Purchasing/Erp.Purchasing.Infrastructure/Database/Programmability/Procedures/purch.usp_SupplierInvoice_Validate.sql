CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_Validate
    @CompanyId          int,
    @Id                 bigint,
    @Number             nvarchar(30),
    @Today              date,
    @PaymentBlockReason tinyint = NULL,
    @ActorId            int
AS
BEGIN
    -- Validarea facturii (02.04, A5 4.8 pasii 1–2): verificarile SQL (stare, dublura, total de control, date), starea, numarul din seria FF si motivul blocarii la plata.
    -- Legaturile, evenimentul si partida (F3) sunt ale handlerului, in aceeasi tranzactie (NET-07). Factura care nu e ciorna: 53403; dublura: 53401; totalul calculat
    -- diferit de totalul documentului furnizorului: 53405; data facturii in viitor: 53416; regularizarea peste avans: 53412; lipsa: 53017. Intoarce versiunea noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @PartnerId int, @Key nvarchar(40), @DocKind tinyint, @Year smallint, @DocDate date, @Total decimal(19,4), @SupplierTotal decimal(19,4);
    SELECT @Status = [Status], @PartnerId = PartnerId, @Key = SupplierDocKey, @DocKind = DocKind, @Year = FiscalYear, @DocDate = DocumentDate, @Total = TotalAmount,
           @SupplierTotal = SupplierTotalAmount
    FROM purch.SupplierInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Factura nu există.', 1;
    IF @Status NOT IN (1, 2)
        THROW 53403, N'Factura nu se mai poate valida în starea ei actuală.', 1;
    IF @DocDate > @Today
        THROW 53416, N'Data facturii nu poate fi în viitor.', 1;
    IF @SupplierTotal IS NOT NULL AND @SupplierTotal <> @Total
        THROW 53405, N'Totalul calculat diferă de totalul de pe factura furnizorului.', 1;
    IF NOT EXISTS (SELECT 1 FROM purch.SupplierInvoiceLine WHERE InvoiceId = @Id)
        THROW 53016, N'Factura nu are linii.', 1;
    IF EXISTS (SELECT 1 FROM purch.SupplierInvoice WITH (UPDLOCK, HOLDLOCK)
               WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND SupplierDocKey = @Key AND DocKind = @DocKind AND FiscalYear = @Year
                 AND [Status] NOT IN (4, 9) AND IsInternalReversal = 0 AND Id <> @Id)
        THROW 53401, N'Factura furnizorului cu acest număr este deja înregistrată în anul ei.', 1;

    -- Regularizarea avansului (A5 4.9): fara depasirea avansului facturat si neregularizat inca de alte facturi validate (53412).
    IF EXISTS (SELECT 1
               FROM (SELECT AdvanceInvoiceId, SUM(-NetAmount) AS Settled FROM purch.SupplierInvoiceLine
                     WHERE InvoiceId = @Id AND AdvanceInvoiceId IS NOT NULL GROUP BY AdvanceInvoiceId) AS x
               JOIN purch.SupplierInvoice AS a ON a.Id = x.AdvanceInvoiceId
               WHERE a.[Status] <> 3 OR x.Settled > a.NetAmount - ISNULL((SELECT SUM(-r.NetAmount) FROM purch.SupplierInvoiceLine AS r
                                                                          JOIN purch.SupplierInvoice AS ri ON ri.Id = r.InvoiceId
                                                                          WHERE r.AdvanceInvoiceId = a.Id AND ri.[Status] = 3 AND ri.Id <> @Id), 0))
        THROW 53412, N'Regularizarea depășește avansul facturat și încă neregularizat.', 1;

    UPDATE purch.SupplierInvoice
    SET [Status] = 3, Number = @Number, PaymentBlockReason = @PaymentBlockReason, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @ActorId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    WHERE Id = @Id;

    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.SupplierInvoice', @DocumentId = @Id,
        @FromStatus = @Status, @ToStatus = 3, @Reason = NULL, @UserId = @ActorId;

    SELECT RowVersion FROM purch.SupplierInvoice WHERE Id = @Id;
END;
