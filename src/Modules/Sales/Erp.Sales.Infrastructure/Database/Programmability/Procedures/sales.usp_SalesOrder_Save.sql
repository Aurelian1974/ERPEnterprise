CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_Save
    @CompanyId  int,
    @Header     nvarchar(max),
    @Lines      nvarchar(max),
    @Today      date,
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Salveaza ciorna comenzii (02.03, V3 3.4–3.6): fara Id in @Header se creeaza (Ciorna, fara numar), altfel se inlocuieste continutul ciornei; dupa
    -- confirmare doar prin revizie (52201). Clientul vizibil utilizatorului (52020); clientul comenzii din oferta nu se schimba (52214). Lipsa (52020);
    -- versiune diferita (52017). Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Id bigint, @PartnerId int, @DocDate date, @Tt int, @Currency char(3), @PriceDate date, @Term smallint, @Warehouse int, @Quote bigint;
    SELECT @Id = Id, @PartnerId = PartnerId, @DocDate = DocDate, @Tt = TransactionTypeId, @Currency = CurrencyCode, @PriceDate = PriceDate,
           @Term = PaymentTermDays, @Warehouse = WarehouseId, @Quote = SourceQuoteId
    FROM OPENJSON(@Header) WITH (Id bigint '$.Id', PartnerId int '$.PartnerId', DocDate date '$.DocDate', TransactionTypeId int '$.TransactionTypeId',
        CurrencyCode char(3) '$.CurrencyCode', PriceDate date '$.PriceDate', PaymentTermDays smallint '$.PaymentTermDays', WarehouseId int '$.WarehouseId',
        SourceQuoteId bigint '$.SourceQuoteId');

    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    IF @Scope <> 1 AND NOT EXISTS (SELECT 1 FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today) WHERE PartnerId = @PartnerId)
        THROW 52020, N'Clientul nu există sau nu este în portofoliul dumneavoastră.', 1;
    IF @Quote IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.SalesQuote WHERE Id = @Quote AND CompanyId = @CompanyId AND PartnerId = @PartnerId)
        THROW 52214, N'Clientul comenzii din ofertă este cel al ofertei.', 1;

    BEGIN TRANSACTION;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.SalesOrder (CompanyId, TransactionTypeId, DocDate, PartnerId, SourceQuoteId, CurrencyCode, PriceDate, PaymentTermDays, WarehouseId, CreatedBy)
        VALUES (@CompanyId, @Tt, @DocDate, @PartnerId, @Quote, @Currency, @PriceDate, @Term, @Warehouse, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @OldQuote bigint, @Current binary(8);
        SELECT @Status = [Status], @OldQuote = SourceQuoteId, @Current = RowVersion
        FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 52020, N'Comanda nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Comanda a fost schimbată de alt utilizator; reîncărcați datele.', 1;
        IF @Status <> 1
            THROW 52201, N'Comanda confirmată se modifică doar prin revizie.', 1;
        UPDATE sales.SalesOrder SET DocDate = @DocDate, PartnerId = @PartnerId, CurrencyCode = @Currency, WarehouseId = @Warehouse, SourceQuoteId = @OldQuote
        WHERE Id = @Id;
    END;

    EXEC sales.usp_SalesOrder_ApplyVersion @Id = @Id, @Header = @Header, @Lines = @Lines, @UserId = @UserId;

    COMMIT;
    SELECT Id, RowVersion FROM sales.SalesOrder WHERE Id = @Id;
END;
