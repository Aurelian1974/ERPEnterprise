CREATE OR ALTER PROCEDURE sales.usp_SalesDocumentSettings_Get
    @CompanyId int
AS
BEGIN
    -- Setarile ofertelor si comenzilor (02.03, V3 3.12; macheta v3-12), din randul setarilor firmei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT QuoteValidityDays, QuoteMaxValidityDays, QuoteSendOnApproval, QuoteFollowUpDays, QuoteExpiryReminderDays, ReservationHorizonDays,
           PromiseHorizonDays, PickLeadDays, PromiseMode, DuplicateCustomerRefAction, OrderValueApproval, ReapprovalTolerancePct, OrderConfirmationSendMode,
           AutoProformaOnAdvance, NewCustomerAdvancePct, ProformaDueDays, ImportAutoConfirm, ImportPriceTolerancePct, RowVersion
    FROM sales.SalesSettings
    WHERE CompanyId = @CompanyId;
END;
