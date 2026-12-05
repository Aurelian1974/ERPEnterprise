CREATE OR ALTER PROCEDURE sales.usp_ReturnSettings_Save
    @CompanyId                int,
    @ReturnQualityCheck       bit,
    @AutoCreditOnReturn       bit,
    @CreditNoteSeriesId       int = NULL,
    @EInvoiceCreditNoteFormat smallint,
    @SgrReturnLookbackDays    smallint,
    @RebateSettlementDay      tinyint,
    @RowVersion               binary(8),
    @UserId                   int
AS
BEGIN
    -- Salveaza setarile retururilor si ale notelor de credit (02.03, V6 3.8). Valori in afara listelor sau o serie care nu e a facturilor firmei: 52011;
    -- versiune diferita: 52017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF ISNULL(@EInvoiceCreditNoteFormat, 0) NOT IN (380, 381) OR ISNULL(@SgrReturnLookbackDays, 0) NOT BETWEEN 1 AND 3650
       OR ISNULL(@RebateSettlementDay, 0) NOT BETWEEN 1 AND 28 OR @ReturnQualityCheck IS NULL OR @AutoCreditOnReturn IS NULL
       OR (@CreditNoteSeriesId IS NOT NULL AND NOT EXISTS (
            SELECT 1 FROM core.NumberSeries AS n JOIN core.DocumentType AS t ON t.Id = n.DocumentTypeId
            WHERE n.Id = @CreditNoteSeriesId AND n.CompanyId = @CompanyId AND t.Code = N'Sales.Invoice'))
        THROW 52011, N'Setările retururilor nu sunt valide.', 1;
    UPDATE sales.SalesSettings
    SET ReturnQualityCheck = @ReturnQualityCheck, AutoCreditOnReturn = @AutoCreditOnReturn, CreditNoteSeriesId = @CreditNoteSeriesId,
        EInvoiceCreditNoteFormat = @EInvoiceCreditNoteFormat, SgrReturnLookbackDays = @SgrReturnLookbackDays, RebateSettlementDay = @RebateSettlementDay,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId AND RowVersion = @RowVersion;
    IF @@ROWCOUNT = 0
        THROW 52017, N'Setările de vânzări au fost modificate de alt utilizator; reîncărcați datele.', 1;
    SELECT Id, RowVersion FROM sales.SalesSettings WHERE CompanyId = @CompanyId;
END;
