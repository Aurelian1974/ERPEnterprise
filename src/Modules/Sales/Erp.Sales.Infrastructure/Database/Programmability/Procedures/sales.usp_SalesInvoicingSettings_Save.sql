CREATE OR ALTER PROCEDURE sales.usp_SalesInvoicingSettings_Save
    @CompanyId                  int,
    @MassInvoicingMode          tinyint,
    @MassInvoicingTime          time(0),
    @MassInvoicingAutoValidate  bit,
    @EmailOnValidation          bit,
    @EInvoiceSendMode           tinyint,
    @EInvoiceSendTimes          nvarchar(50) = NULL,
    @EInvoiceForeignPartners    bit,
    @EInvoiceAttachPdf          bit,
    @EInvoiceSendDeadlineDays   tinyint,
    @UninvoicedVatAtMonthEnd    tinyint,
    @PublicAuthorityMaxTermDays smallint,
    @CashPaymentLimitCheck      bit,
    @CashPaymentLimitAmount     decimal(19,2),
    @RowVersion                 binary(8),
    @UserId                     int
AS
BEGIN
    -- Salveaza setarile facturarii (V5 3.10). Valori in afara listelor: 52011; versiune diferita: 52017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF ISNULL(@MassInvoicingMode, 9) NOT IN (0, 1) OR ISNULL(@EInvoiceSendMode, 0) NOT IN (1, 2) OR ISNULL(@UninvoicedVatAtMonthEnd, 0) NOT IN (1, 2)
       OR ISNULL(@EInvoiceSendDeadlineDays, 0) = 0 OR @PublicAuthorityMaxTermDays < 0 OR @CashPaymentLimitAmount < 0 OR @MassInvoicingTime IS NULL
        THROW 52011, N'Setările facturării nu sunt valide.', 1;
    UPDATE sales.SalesSettings
    SET MassInvoicingMode = @MassInvoicingMode, MassInvoicingTime = @MassInvoicingTime, MassInvoicingAutoValidate = @MassInvoicingAutoValidate,
        EmailOnValidation = @EmailOnValidation, EInvoiceSendMode = @EInvoiceSendMode, EInvoiceSendTimes = NULLIF(LTRIM(RTRIM(@EInvoiceSendTimes)), N''),
        EInvoiceForeignPartners = @EInvoiceForeignPartners, EInvoiceAttachPdf = @EInvoiceAttachPdf, EInvoiceSendDeadlineDays = @EInvoiceSendDeadlineDays,
        UninvoicedVatAtMonthEnd = @UninvoicedVatAtMonthEnd, PublicAuthorityMaxTermDays = @PublicAuthorityMaxTermDays,
        CashPaymentLimitCheck = @CashPaymentLimitCheck, CashPaymentLimitAmount = @CashPaymentLimitAmount, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId AND RowVersion = @RowVersion;
    IF @@ROWCOUNT = 0
        THROW 52017, N'Setările de vânzări au fost modificate de alt utilizator; reîncărcați datele.', 1;
    SELECT Id, RowVersion FROM sales.SalesSettings WHERE CompanyId = @CompanyId;
END;
