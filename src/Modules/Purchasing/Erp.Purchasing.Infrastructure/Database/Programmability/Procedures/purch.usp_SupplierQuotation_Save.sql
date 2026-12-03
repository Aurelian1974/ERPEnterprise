CREATE OR ALTER PROCEDURE purch.usp_SupplierQuotation_Save
    @Id                bigint = NULL,
    @CompanyId         int,
    @TransactionTypeId int,
    @PartnerId         int,
    @RfqId             bigint = NULL,
    @Number            nvarchar(30) = NULL,
    @SupplierReference nvarchar(60) = NULL,
    @QuoteDate         date,
    @ValidUntil        date,
    @CurrencyCode      char(3),
    @PaymentTermDays   smallint = NULL,
    @LeadTimeDays      smallint = NULL,
    @Incoterm          varchar(3) = NULL,
    @IncotermPlace     nvarchar(100) = NULL,
    @FreightAmount     decimal(19,4),
    @MinOrderAmount    decimal(19,4) = NULL,
    @Notes             nvarchar(1000) = NULL,
    @Source            tinyint,
    @Register          bit,
    @ReplaceActive     bit,
    @Lines             nvarchar(max),
    @RowVersion        binary(8) = NULL,
    @UserId            int
AS
BEGIN
    -- Oferta furnizorului (02.04 A2 3.5): din cerere doar pentru un furnizor invitat (53111); o singura oferta activa a furnizorului la aceeasi cerere (regula 7,
    -- 53112), iar cu @ReplaceActive versiunea noua o inlocuieste pe cea veche („Inlocuita”). Inregistrata: numarul OF si furnizorul cererii in „Oferta primita”.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1 AND IsSupplier = 1)
        THROW 53002, N'Partenerul nu există, e inactiv sau nu are rolul de furnizor.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.Currency WHERE Code = @CurrencyCode AND IsActive = 1)
        THROW 53015, N'Moneda nu există sau este inactivă.', 1;

    BEGIN TRANSACTION;
    DECLARE @Version smallint = 1, @Replaced bigint = NULL;
    IF @RfqId IS NOT NULL
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM purch.Rfq WITH (UPDLOCK, HOLDLOCK) WHERE Id = @RfqId AND CompanyId = @CompanyId AND [Status] = 3)
            THROW 53102, N'Ofertele se înregistrează pe o cerere trimisă și neatribuită.', 1;
        IF NOT EXISTS (SELECT 1 FROM purch.RfqSupplier WHERE RfqId = @RfqId AND PartnerId = @PartnerId)
            THROW 53111, N'Furnizorul nu este invitat la cererea de ofertă.', 1;

        DECLARE @Active bigint, @ActiveVersion smallint;
        SELECT TOP (1) @Active = Id, @ActiveVersion = [Version] FROM purch.SupplierQuotation WITH (UPDLOCK, HOLDLOCK)
        WHERE RfqId = @RfqId AND PartnerId = @PartnerId AND [Status] IN (1, 3, 5) AND Id <> ISNULL(@Id, 0);
        IF @Active IS NOT NULL
        BEGIN
            IF @ReplaceActive = 0
                THROW 53112, N'Furnizorul are deja o ofertă activă la această cerere; înregistrați o versiune nouă care o înlocuiește.', 1;
            SET @Replaced = @Active;
        END;
        SET @Version = ISNULL((SELECT MAX([Version]) FROM purch.SupplierQuotation WHERE RfqId = @RfqId AND PartnerId = @PartnerId AND Id <> ISNULL(@Id, 0)), 0) + 1;
    END;

    IF @Id IS NULL
    BEGIN
        IF @Replaced IS NOT NULL
            UPDATE purch.SupplierQuotation SET [Status] = 8, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Replaced;
        INSERT INTO purch.SupplierQuotation (CompanyId, Number, TransactionTypeId, SupplierReference, PartnerId, RfqId, [Version], QuoteDate, ValidUntil, CurrencyCode,
            PaymentTermDays, LeadTimeDays, Incoterm, IncotermPlace, FreightAmount, MinOrderAmount, Notes, Source, [Status], CreatedBy)
        VALUES (@CompanyId, @Number, @TransactionTypeId, @SupplierReference, @PartnerId, @RfqId, @Version, @QuoteDate, @ValidUntil, @CurrencyCode,
            @PaymentTermDays, @LeadTimeDays, @Incoterm, @IncotermPlace, @FreightAmount, @MinOrderAmount, @Notes, @Source, CASE WHEN @Register = 1 THEN 3 ELSE 1 END, @UserId);
        SET @Id = SCOPE_IDENTITY();
        IF @Replaced IS NOT NULL
            UPDATE purch.SupplierQuotation SET ReplacedById = @Id WHERE Id = @Replaced;
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @OldPartner int, @OldRfq bigint;
        SELECT @Status = [Status], @OldPartner = PartnerId, @OldRfq = RfqId, @Version = [Version]
        FROM purch.SupplierQuotation WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 53017, N'Oferta nu există.', 1;
        IF @Status NOT IN (1, 3) OR @OldPartner <> @PartnerId OR ISNULL(@OldRfq, 0) <> ISNULL(@RfqId, 0)
            THROW 53102, N'Oferta nu mai poate fi modificată (sau i s-a schimbat furnizorul ori cererea).', 1;
        IF @Replaced IS NOT NULL
            THROW 53112, N'Furnizorul are deja o altă ofertă activă la această cerere.', 1;
        UPDATE purch.SupplierQuotation
        SET Number = ISNULL(Number, @Number), SupplierReference = @SupplierReference, QuoteDate = @QuoteDate, ValidUntil = @ValidUntil, CurrencyCode = @CurrencyCode,
            PaymentTermDays = @PaymentTermDays, LeadTimeDays = @LeadTimeDays, Incoterm = @Incoterm, IncotermPlace = @IncotermPlace, FreightAmount = @FreightAmount,
            MinOrderAmount = @MinOrderAmount, Notes = @Notes, [Status] = CASE WHEN @Register = 1 THEN 3 ELSE [Status] END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND (@RowVersion IS NULL OR RowVersion = @RowVersion);
        IF @@ROWCOUNT = 0
            THROW 53014, N'Oferta a fost modificată de alt utilizator; reîncărcați datele.', 1;
        DELETE FROM purch.SupplierQuotationLine WHERE QuotationId = @Id;
    END;

    INSERT INTO purch.SupplierQuotationLine (QuotationId, LineNumber, RfqLineId, ItemVariantId, Description, UomId, UomFactor, Qty, MinQty, UnitPrice, DiscountPct,
        LeadTimeDays, IsAlternative, Notes)
    SELECT @Id, LineNumber, RfqLineId, ItemVariantId, NULLIF(LTRIM(RTRIM(Description)), N''), UomId, UomFactor, Qty, MinQty, UnitPrice, DiscountPct, LeadTimeDays,
           IsAlternative, NULLIF(LTRIM(RTRIM(Notes)), N'')
    FROM OPENJSON(@Lines) WITH (LineNumber smallint, RfqLineId bigint, ItemVariantId int, Description nvarchar(300), UomId int, UomFactor decimal(19,6), Qty decimal(19,6),
        MinQty decimal(19,6), UnitPrice decimal(19,6), DiscountPct decimal(9,4), LeadTimeDays smallint, IsAlternative bit, Notes nvarchar(500));

    IF @RfqId IS NOT NULL AND EXISTS (SELECT 1 FROM purch.SupplierQuotationLine AS l LEFT JOIN purch.RfqLine AS r ON r.Id = l.RfqLineId AND r.RfqId = @RfqId
                                      WHERE l.QuotationId = @Id AND r.Id IS NULL)
        THROW 53102, N'O linie a ofertei nu aparține cererii.', 1;

    IF @RfqId IS NOT NULL AND (@Register = 1 OR EXISTS (SELECT 1 FROM purch.SupplierQuotation WHERE Id = @Id AND [Status] = 3))
        UPDATE purch.RfqSupplier SET [Status] = 3, RespondedAt = SYSUTCDATETIME(), QuotationId = @Id, DeclineReason = NULL
        WHERE RfqId = @RfqId AND PartnerId = @PartnerId;
    COMMIT;

    SELECT q.Id, q.Number, q.[Version], @Replaced AS ReplacedId FROM purch.SupplierQuotation AS q WHERE q.Id = @Id;
END;
GO
