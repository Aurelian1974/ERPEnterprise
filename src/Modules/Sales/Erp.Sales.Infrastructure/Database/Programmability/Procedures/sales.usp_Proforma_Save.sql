CREATE OR ALTER PROCEDURE sales.usp_Proforma_Save
    @CompanyId  int,
    @Header     nvarchar(max),
    @Lines      nvarchar(max),
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Ciorna proformei (02.03, V3 3.11): antetul si liniile calculate de aplicatie (SP-13), liniile rescrise integral. Proforma emisa nu se modifica (52220).
    -- Avansurile neanulate ale sursei (comanda sau oferta) nu depasesc totalul ei cu TVA (52219). Clientul sursei este al proformei (52018).
    -- Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Id bigint = JSON_VALUE(@Header, '$.Id'), @Kind tinyint = JSON_VALUE(@Header, '$.Kind'), @PartnerId int = JSON_VALUE(@Header, '$.PartnerId'),
            @OrderId bigint = JSON_VALUE(@Header, '$.SalesOrderId'), @QuoteId bigint = JSON_VALUE(@Header, '$.SalesQuoteId'),
            @Total decimal(19,4) = JSON_VALUE(@Header, '$.TotalAmount');

    BEGIN TRANSACTION;

    IF @Id IS NOT NULL
    BEGIN
        DECLARE @Status tinyint, @Current binary(8);
        SELECT @Status = [Status], @Current = RowVersion FROM sales.SalesProforma WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 52020, N'Proforma nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Proforma a fost schimbată de alt utilizator; reîncărcați datele.', 1;
        IF @Status <> 1
            THROW 52220, N'Proforma emisă nu se modifică; anulați-o și emiteți alta.', 1;
    END;

    DECLARE @SourceTotal decimal(19,4), @SourcePartner int;
    IF @OrderId IS NOT NULL
        SELECT @SourceTotal = TotalAmount, @SourcePartner = PartnerId FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK)
        WHERE Id = @OrderId AND CompanyId = @CompanyId AND [Status] IN (3, 4);
    ELSE IF @QuoteId IS NOT NULL
        SELECT @SourceTotal = TotalAmount, @SourcePartner = PartnerId FROM sales.SalesQuote WITH (UPDLOCK, HOLDLOCK)
        WHERE Id = @QuoteId AND CompanyId = @CompanyId AND [Status] IN (5, 6, 7);
    IF (@OrderId IS NOT NULL OR @QuoteId IS NOT NULL) AND (@SourceTotal IS NULL OR @SourcePartner <> @PartnerId)
        THROW 52018, N'Documentul sursă nu e o comandă confirmată sau o ofertă aprobată a clientului.', 1;

    IF @Kind = 2 AND @Total + ISNULL((SELECT SUM(TotalAmount) FROM sales.SalesProforma
                                      WHERE CompanyId = @CompanyId AND Kind = 2 AND [Status] <> 9 AND (@Id IS NULL OR Id <> @Id)
                                        AND ((@OrderId IS NOT NULL AND SalesOrderId = @OrderId) OR (@QuoteId IS NOT NULL AND SalesQuoteId = @QuoteId))), 0) > @SourceTotal
        THROW 52219, N'Avansurile cerute prin proforme depășesc totalul cu TVA al documentului sursă.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.SalesProforma (CompanyId, TransactionTypeId, DocDate, DueDate, Kind, PartnerId, SalesOrderId, SalesQuoteId, AdvancePct, AdvanceAmount,
            CurrencyCode, ExchangeRate, NetAmount, VatAmount, TotalAmount, TotalAmountRon, Email, Note, CreatedBy)
        SELECT @CompanyId, h.TransactionTypeId, h.DocDate, h.DueDate, h.Kind, h.PartnerId, h.SalesOrderId, h.SalesQuoteId, h.AdvancePct, h.AdvanceAmount,
            h.CurrencyCode, h.ExchangeRate, h.NetAmount, h.VatAmount, h.TotalAmount, h.TotalAmountRon, h.Email, h.Note, @UserId
        FROM OPENJSON(@Header) WITH (TransactionTypeId int, DocDate date, DueDate date, Kind tinyint, PartnerId int, SalesOrderId bigint, SalesQuoteId bigint,
            AdvancePct decimal(9,4), AdvanceAmount decimal(19,4), CurrencyCode char(3), ExchangeRate decimal(19,6), NetAmount decimal(19,4),
            VatAmount decimal(19,4), TotalAmount decimal(19,4), TotalAmountRon decimal(19,4), Email nvarchar(254), Note nvarchar(1000)) AS h;
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE p SET DocDate = h.DocDate, DueDate = h.DueDate, AdvancePct = h.AdvancePct, AdvanceAmount = h.AdvanceAmount, ExchangeRate = h.ExchangeRate,
            NetAmount = h.NetAmount, VatAmount = h.VatAmount, TotalAmount = h.TotalAmount, TotalAmountRon = h.TotalAmountRon, Email = h.Email, Note = h.Note,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        FROM sales.SalesProforma AS p
        CROSS JOIN OPENJSON(@Header) WITH (DocDate date, DueDate date, AdvancePct decimal(9,4), AdvanceAmount decimal(19,4), ExchangeRate decimal(19,6),
            NetAmount decimal(19,4), VatAmount decimal(19,4), TotalAmount decimal(19,4), TotalAmountRon decimal(19,4), Email nvarchar(254), Note nvarchar(1000)) AS h
        WHERE p.Id = @Id;
        DELETE FROM sales.SalesProformaLine WHERE ProformaId = @Id;
    END;

    INSERT INTO sales.SalesProformaLine (ProformaId, [LineNo], SourceLineId, ItemVariantId, UomId, Qty, UnitPrice, [Description], VatRateId, VatPercent, NetAmount,
        VatAmount)
    SELECT @Id, l.[LineNo], l.SourceLineId, l.ItemVariantId, l.UomId, l.Qty, l.UnitPrice, l.[Description], l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount
    FROM OPENJSON(@Lines) WITH ([LineNo] smallint, SourceLineId bigint, ItemVariantId int, UomId int, Qty decimal(19,6), UnitPrice decimal(19,6),
        [Description] nvarchar(1000), VatRateId int, VatPercent decimal(9,4), NetAmount decimal(19,4), VatAmount decimal(19,4)) AS l;

    COMMIT;
    SELECT Id, RowVersion FROM sales.SalesProforma WHERE Id = @Id;
END;
