CREATE OR ALTER PROCEDURE sales.usp_SalesDocumentSettings_Save
    @CompanyId                  int,
    @QuoteValidityDays          smallint,
    @QuoteMaxValidityDays       smallint,
    @QuoteSendOnApproval        bit,
    @QuoteFollowUpDays          smallint,
    @QuoteExpiryReminderDays    smallint,
    @ReservationHorizonDays     smallint,
    @PromiseHorizonDays         smallint,
    @PickLeadDays               smallint,
    @PromiseMode                tinyint,
    @DuplicateCustomerRefAction tinyint,
    @OrderValueApproval         bit,
    @ReapprovalTolerancePct     decimal(9,4),
    @OrderConfirmationSendMode  tinyint,
    @AutoProformaOnAdvance      bit,
    @NewCustomerAdvancePct      decimal(9,4),
    @ProformaDueDays            smallint,
    @ImportAutoConfirm          bit,
    @ImportPriceTolerancePct    decimal(9,4),
    @RowVersion                 binary(8),
    @UserId                     int
AS
BEGIN
    -- Salveaza setarile ofertelor si comenzilor (V3 3.12). Valori in afara intervalelor: 52011; versiune diferita: 52017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF ISNULL(@QuoteValidityDays, 0) <= 0 OR ISNULL(@QuoteMaxValidityDays, 0) < @QuoteValidityDays OR ISNULL(@QuoteFollowUpDays, -1) < 0
       OR ISNULL(@QuoteExpiryReminderDays, -1) < 0 OR ISNULL(@ReservationHorizonDays, -1) < 0 OR ISNULL(@PromiseHorizonDays, 0) <= 0
       OR ISNULL(@PickLeadDays, -1) < 0 OR ISNULL(@PromiseMode, 0) NOT IN (1, 2) OR ISNULL(@DuplicateCustomerRefAction, 0) NOT IN (1, 2)
       OR ISNULL(@ReapprovalTolerancePct, -1) NOT BETWEEN 0 AND 100 OR ISNULL(@OrderConfirmationSendMode, 0) NOT IN (1, 2)
       OR ISNULL(@NewCustomerAdvancePct, -1) NOT BETWEEN 0 AND 100 OR ISNULL(@ProformaDueDays, -1) NOT BETWEEN 0 AND 365
       OR ISNULL(@ImportPriceTolerancePct, -1) NOT BETWEEN 0 AND 100
       OR @QuoteSendOnApproval IS NULL OR @OrderValueApproval IS NULL OR @AutoProformaOnAdvance IS NULL OR @ImportAutoConfirm IS NULL
        THROW 52011, N'Setările ofertelor și comenzilor nu sunt valide: zilele nu sunt negative, valabilitatea maximă nu e sub cea implicită, procentele sunt între 0 și 100.', 1;

    UPDATE sales.SalesSettings
    SET QuoteValidityDays = @QuoteValidityDays, QuoteMaxValidityDays = @QuoteMaxValidityDays, QuoteSendOnApproval = @QuoteSendOnApproval,
        QuoteFollowUpDays = @QuoteFollowUpDays, QuoteExpiryReminderDays = @QuoteExpiryReminderDays, ReservationHorizonDays = @ReservationHorizonDays,
        PromiseHorizonDays = @PromiseHorizonDays, PickLeadDays = @PickLeadDays, PromiseMode = @PromiseMode, DuplicateCustomerRefAction = @DuplicateCustomerRefAction,
        OrderValueApproval = @OrderValueApproval, ReapprovalTolerancePct = @ReapprovalTolerancePct, OrderConfirmationSendMode = @OrderConfirmationSendMode,
        AutoProformaOnAdvance = @AutoProformaOnAdvance, NewCustomerAdvancePct = @NewCustomerAdvancePct, ProformaDueDays = @ProformaDueDays,
        ImportAutoConfirm = @ImportAutoConfirm, ImportPriceTolerancePct = @ImportPriceTolerancePct,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId AND RowVersion = @RowVersion;

    IF @@ROWCOUNT = 0
        THROW 52017, N'Setările de vânzări au fost modificate de alt utilizator; reîncărcați datele.', 1;

    SELECT Id, RowVersion FROM sales.SalesSettings WHERE CompanyId = @CompanyId;
END;
