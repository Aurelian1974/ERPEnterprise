CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_Validate
    @CompanyId int,
    @Id        bigint,
    @Number    nvarchar(30),
    @Today     date,
    @ActorId   int
AS
BEGIN
    -- Validarea NIR-ului: verificarile din A4 4.6 pasul 1 pe care le poate face SQL-ul, apoi starea, numarul din seria NIR si data contabila (02.04, A4 3.2, 4.6). Stocul
    -- (IStockLedger.PostAsync), legaturile si evenimentul sunt ale handlerului, in aceeasi tranzactie (NET-07). NIR nu e in ciorna: 53301; fara nicio cantitate
    -- acceptata: 53016; urmarire lipsa sau suma randurilor diferita de cantitatea acceptata: 53304; data in viitor sau inaintea datei comenzii sau avizului: 53315;
    -- NIR in valuta fara curs: 53313; NIR lipsa: 53017. Intoarce versiunea noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @ReceiptDate date, @Currency char(3), @RateDate date;
    SELECT @Status = [Status], @ReceiptDate = ReceiptDate, @Currency = CurrencyCode, @RateDate = ExchangeRateDate
    FROM purch.GoodsReceipt WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'NIR-ul nu există.', 1;
    IF @Status = 2
        THROW 53305, N'Numărarea NIR-ului nu e încheiată; închideți numărarea înainte de validare.', 1;
    IF @Status <> 1
        THROW 53301, N'NIR-ul nu se mai poate valida în starea lui actuală.', 1;
    IF NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine WHERE ReceiptId = @Id AND AcceptedQty > 0)
        THROW 53016, N'NIR-ul nu are nicio cantitate acceptată.', 1;

    IF EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS l
               WHERE l.ReceiptId = @Id AND l.AcceptedQty > 0
                 AND ISNULL((SELECT SUM(t.Qty) FROM purch.GoodsReceiptLineTracking AS t WHERE t.LineId = l.Id), 0) <> l.AcceptedQty)
        THROW 53304, N'Suma rândurilor de urmărire diferă de cantitatea acceptată a unei linii.', 1;

    IF @ReceiptDate > @Today
        THROW 53315, N'Data recepției nu poate fi în viitor.', 1;
    IF EXISTS (SELECT 1 FROM core.DocumentLink AS d
               LEFT JOIN purch.PurchaseOrder AS o ON d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND o.Id = d.SourceDocumentId
               LEFT JOIN purch.SupplierDeliveryNote AS n ON d.SourceDocumentType = 'Purchasing.SupplierDeliveryNote' AND n.Id = d.SourceDocumentId
               WHERE d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.DestDocumentId = @Id AND d.State IN (1, 2)
                 AND (@ReceiptDate < o.DocDate OR @ReceiptDate < CAST(n.ArrivedAt AS date)))
        THROW 53315, N'Data recepției nu poate fi înaintea datei comenzii sau a sosirii avizului.', 1;
    IF @Currency <> 'RON' AND @RateDate IS NULL
        THROW 53313, N'NIR-ul în valută nu are curs BNR la data recepției.', 1;

    UPDATE purch.GoodsReceipt
    SET [Status] = 3, Number = @Number, AccountingDate = ReceiptDate, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @ActorId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    WHERE Id = @Id;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.GoodsReceipt', @DocumentId = @Id,
        @FromStatus = 1, @ToStatus = 3, @Reason = NULL, @UserId = @ActorId;

    SELECT RowVersion FROM purch.GoodsReceipt WHERE Id = @Id;
END;
