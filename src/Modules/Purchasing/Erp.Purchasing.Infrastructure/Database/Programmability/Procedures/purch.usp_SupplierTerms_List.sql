CREATE OR ALTER PROCEDURE purch.usp_SupplierTerms_List
    @CompanyId   int,
    @OnlyBlocked bit = 0
AS
BEGIN
    -- Furnizorii cu conditii salvate in firma (02.04, A1 3.4), cu numele partenerului; optional doar cei blocati.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT t.PartnerId, p.Name AS PartnerName, t.CurrencyCode, t.PaymentTermDays, t.PaymentMethodId, t.LeadTimeDays, t.MinOrderAmount, t.Incoterm,
           t.IncotermPlace, t.TransportModeCode, t.TransactionNatureCode, t.DefaultWarehouseId, t.BuyerUserId, t.DefaultOrderTransactionTypeId,
           t.DefaultReceiptTransactionTypeId, t.DefaultInvoiceTransactionTypeId, t.OrderChannel, t.OrderEmail, t.RequiresOrder, t.ReceiptTolerancePct,
           t.ReceiptMinShelfLifePct, t.IsBlocked, t.BlockReason, t.IsCritical, t.Rating, t.Notes, t.RowVersion,
           t.ConfirmationRequired, t.AutoEmailSupplier, p.Email AS PartnerEmail
    FROM purch.SupplierTerms AS t
    JOIN core.Partner AS p ON p.Id = t.PartnerId
    WHERE t.CompanyId = @CompanyId AND (@OnlyBlocked = 0 OR t.IsBlocked = 1)
    ORDER BY p.Name, t.PartnerId;
END;
