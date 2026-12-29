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
    -- Tot aici, ultimul pret al furnizorului din catalog (A1 3.6, SupplierItem.LastPrice), sursa a doua a pretului propus pe comanda.
    -- Nota de credit din factura (FS-FF: DocKind 3, IsInternalReversal 0, cu linii din 'Purchasing.SupplierInvoice'; A5 4.11, R210): o factura corectata care nu mai e
    -- validata opreste nota, 53422. Documentele sursa le blocheaza handlerul la inceputul comenzii (purch.usp_PurchaseDocument_Lock, si la stornarea facturii); aici
    -- randurile facturilor corectate se citesc blocat, prin cheia primara, ca verificarea sa tina si la apelul direct al procedurii.
    -- Cifrele: [Status] 1 ciorna, 2 in aprobare, 3 validata, 4 stornata, 9 anulata; DocKind 1 factura, 2 avans, 3 nota de credit; IsInternalReversal 0 = nota
    -- primita de la furnizor, 1 = stornarea interna; LineKind 1 marfa, 2 serviciu.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @PartnerId int, @Key nvarchar(40), @DocKind tinyint, @Year smallint, @DocDate date, @Total decimal(19,4), @SupplierTotal decimal(19,4),
            @Internal bit;
    SELECT @Status = [Status], @PartnerId = PartnerId, @Key = SupplierDocKey, @DocKind = DocKind, @Year = FiscalYear, @DocDate = DocumentDate, @Total = TotalAmount,
           @SupplierTotal = SupplierTotalAmount, @Internal = IsInternalReversal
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

    -- Nota de credit din factura: facturile corectate trebuie sa fie inca validate (53422).
    IF @DocKind = 3 AND @Internal = 0
    BEGIN
        DECLARE @CorrectedIds TABLE (Id bigint PRIMARY KEY);
        INSERT INTO @CorrectedIds (Id)
        SELECT DISTINCT s.InvoiceId
        FROM purch.SupplierInvoiceLine AS n
        JOIN purch.SupplierInvoiceLine AS s ON s.Id = n.SourceLineId
        WHERE n.InvoiceId = @Id AND n.SourceDocumentType = 'Purchasing.SupplierInvoice';

        DECLARE @Corrected TABLE (Id bigint PRIMARY KEY, [Status] tinyint NOT NULL, SupplierDocNo nvarchar(40) NOT NULL);
        INSERT INTO @Corrected (Id, [Status], SupplierDocNo)
        SELECT c.Id, c.[Status], c.SupplierDocNo
        FROM @CorrectedIds AS x
        INNER LOOP JOIN purch.SupplierInvoice AS c WITH (UPDLOCK, FORCESEEK (PK_SupplierInvoice (Id))) ON c.Id = x.Id
        WHERE c.CompanyId = @CompanyId;
        IF EXISTS (SELECT 1 FROM @Corrected WHERE [Status] <> 3)
        BEGIN
            DECLARE @CorrectedMessage nvarchar(2048);
            SELECT TOP (1) @CorrectedMessage = core.fn_ThrowMessage(CONCAT(N'Factura corectată ', c.SupplierDocNo,
                N' nu mai este validată (a fost stornată); nota de credit nu se mai poate valida.'))
            FROM @Corrected AS c WHERE c.[Status] <> 3 ORDER BY c.Id;
            THROW 53422, @CorrectedMessage, 1;
        END;
    END;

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

    -- Ultimul pret de achizitie (A1 3.6, A5): numai factura obisnuita (nu avans sau nota de credit), liniile de marfa si servicii cu cantitate pozitiva.
    -- Pretul net de reducere al ultimei linii a variantei, adus din UM-ul facturii in UM-ul de cumparare al randului din catalog, in moneda facturii;
    -- se actualizeaza randurile active ale furnizorului (ale firmei sau comune), fara sa coboare data unui pret mai nou deja inregistrat.
    IF @DocKind = 1
    BEGIN
        DECLARE @Currency char(3) = (SELECT CurrencyCode FROM purch.SupplierInvoice WHERE Id = @Id);
        WITH LastLine AS (
            SELECT l.ItemVariantId, l.UnitPrice * (1 - l.DiscountPct / 100) / l.UomFactor AS PriceBase,
                   ROW_NUMBER() OVER (PARTITION BY l.ItemVariantId ORDER BY l.LineNumber DESC) AS Rn
            FROM purch.SupplierInvoiceLine AS l
            WHERE l.InvoiceId = @Id AND l.LineKind IN (1, 2) AND l.Qty > 0 AND l.AdvanceInvoiceId IS NULL)
        UPDATE s
        SET LastPrice = ROUND(x.PriceBase * iu.FactorToBase, 6), LastPriceCurrency = @Currency, LastPurchaseDate = @DocDate,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        FROM purch.SupplierItem AS s
        JOIN LastLine AS x ON x.ItemVariantId = s.ItemVariantId AND x.Rn = 1
        JOIN core.ItemVariant AS v ON v.Id = s.ItemVariantId
        JOIN core.v_ItemUom AS iu ON iu.ItemId = v.ItemId AND iu.UomId = s.PurchaseUomId
        WHERE s.PartnerId = @PartnerId AND (s.CompanyId IS NULL OR s.CompanyId = @CompanyId) AND s.IsActive = 1
          AND (s.LastPurchaseDate IS NULL OR s.LastPurchaseDate <= @DocDate);
    END;

    SELECT RowVersion FROM purch.SupplierInvoice WHERE Id = @Id;
END;
