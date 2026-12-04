CREATE OR ALTER PROCEDURE sales.usp_Quote_Save
    @CompanyId  int,
    @Header     nvarchar(max),
    @Lines      nvarchar(max),
    @Today      date,
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Salveaza ciorna ofertei (02.03, V3 3.1–3.3): fara Id in @Header se creeaza (Ciorna, fara numar), altfel se inlocuieste continutul unei ciorne sau al
    -- unei oferte aprobate (care revine in ciorna). Trimisa sau mai departe: doar prin revizie (52201). Clientul vizibil utilizatorului (52020), clientul nu
    -- se schimba dupa numerotare (52214). Lipsa (52020); versiune diferita (52017). Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Id bigint, @PartnerId int, @DocDate date, @Tt int, @Kind tinyint, @Currency char(3), @PriceDate date, @Term smallint, @Valid date;
    SELECT @Id = Id, @PartnerId = PartnerId, @DocDate = DocDate, @Tt = TransactionTypeId, @Kind = Kind,
           @Currency = CurrencyCode, @PriceDate = PriceDate, @Term = PaymentTermDays, @Valid = ValidUntil
    FROM OPENJSON(@Header) WITH (Id bigint '$.Id', PartnerId int '$.PartnerId', DocDate date '$.DocDate',
        TransactionTypeId int '$.TransactionTypeId', Kind tinyint '$.Kind', CurrencyCode char(3) '$.CurrencyCode', PriceDate date '$.PriceDate',
        PaymentTermDays smallint '$.PaymentTermDays', ValidUntil date '$.ValidUntil');

    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    IF @Scope <> 1 AND NOT EXISTS (SELECT 1 FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today) WHERE PartnerId = @PartnerId)
        THROW 52020, N'Clientul nu există sau nu este în portofoliul dumneavoastră.', 1;

    BEGIN TRANSACTION;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.SalesQuote (CompanyId, TransactionTypeId, DocDate, QuoteKind, PartnerId, CurrencyCode, PriceDate, PaymentTermDays, ValidUntil, CreatedBy)
        VALUES (@CompanyId, @Tt, @DocDate, @Kind, @PartnerId, @Currency, @PriceDate, @Term, @Valid, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @OldPartner int, @Number nvarchar(30), @Current binary(8);
        SELECT @Status = [Status], @OldPartner = PartnerId, @Number = Number, @Current = RowVersion
        FROM sales.SalesQuote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 52020, N'Oferta nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Oferta a fost schimbată de alt utilizator; reîncărcați datele.', 1;
        IF @Status NOT IN (1, 5)
            THROW 52201, N'Oferta trimisă sau închisă nu se mai modifică; faceți o revizie.', 1;
        IF @Number IS NOT NULL AND @OldPartner <> @PartnerId
            THROW 52214, N'Clientul ofertei numerotate nu se schimbă.', 1;
        UPDATE sales.SalesQuote SET [Status] = 1, ApprovedAt = NULL, ApprovedBy = NULL, ApprovedNetAmountRon = NULL, TransactionTypeId = @Tt, DocDate = @DocDate,
            QuoteKind = @Kind, PartnerId = @PartnerId, CurrencyCode = @Currency
        WHERE Id = @Id;
    END;

    EXEC sales.usp_Quote_ApplyVersion @Id = @Id, @Header = @Header, @Lines = @Lines, @UserId = @UserId;

    COMMIT;
    SELECT Id, RowVersion FROM sales.SalesQuote WHERE Id = @Id;
END;
