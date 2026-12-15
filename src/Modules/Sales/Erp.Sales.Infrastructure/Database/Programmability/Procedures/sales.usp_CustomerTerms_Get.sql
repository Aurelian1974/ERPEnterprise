CREATE OR ALTER PROCEDURE sales.usp_CustomerTerms_Get
    @CompanyId int,
    @PartnerId int
AS
BEGIN
    -- Conditiile clientului in firma (02.03, V1 3.4), salvate si efective (precedenta client -> grupa comerciala -> firma). Clientul fara rand
    -- primeste valorile implicite ale firmei si RowVersion NULL (nu se scrie nimic). Termenul de plata fara valoare nici pe client, nici pe grupa
    -- este 30 de zile. Partener inexistent: 52018.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId)
        THROW 52018, N'Clientul nu există.', 1;

    DECLARE @Mode tinyint = 2, @Overdue smallint = 30, @Grouping tinyint = 1, @OrderRef bit = 0, @PaymentMethodId int, @MaxTerm smallint = 60;
    SELECT @Mode = CreditCheckMode, @Overdue = OverdueBlockDays, @Grouping = DefaultInvoiceGrouping, @OrderRef = RequiresCustomerOrderRef,
           @PaymentMethodId = DefaultPaymentMethodId, @MaxTerm = MaxPaymentTermDays
    FROM sales.SalesSettings WHERE CompanyId = @CompanyId;
    SET @PaymentMethodId = COALESCE(@PaymentMethodId, (SELECT Id FROM core.PaymentMethod WHERE CodeKey = N'OP'));

    SELECT p.Id AS PartnerId, p.Name AS PartnerName, p.FiscalCode, p.IsCustomer, p.PartnerType,
           t.CustomerGroupId, t.SalesChannelId, t.PriceListId, COALESCE(t.CurrencyCode, 'RON') AS CurrencyCode, t.PaymentTermDays, t.PaymentMethodId,
           t.CreditLimitAmount, t.CreditCheckMode, t.OverdueBlockDays, COALESCE(t.CashOnly, CAST(0 AS bit)) AS CashOnly, t.PayerPartnerId,
           t.SalesAgentId, t.SalesZoneId, t.ShippingMethodId, t.DefaultWarehouseId, COALESCE(t.InvoiceGrouping, @Grouping) AS InvoiceGrouping,
           COALESCE(t.RequiresCustomerOrderRef, @OrderRef) AS RequiresCustomerOrderRef, COALESCE(t.RequiresCustomerItemCodes, CAST(0 AS bit)) AS RequiresCustomerItemCodes,
           COALESCE(t.PrintCustomerNames, CAST(0 AS bit)) AS PrintCustomerNames, COALESCE(t.PrintValuesOnDeliveryNote, CAST(1 AS bit)) AS PrintValuesOnDeliveryNote,
           COALESCE(t.AllowPartialDelivery, CAST(1 AS bit)) AS AllowPartialDelivery, COALESCE(t.ReservationPriority, CAST(5 AS tinyint)) AS ReservationPriority,
           t.RequiredAdvancePct, t.ConsignmentReportFrequency, t.Incoterm, t.IncotermPlace, t.TransportModeCode, t.TransactionNatureCode,
           t.DefaultQuoteTransactionTypeId, t.DefaultOrderTransactionTypeId, t.DefaultDeliveryTransactionTypeId, t.DefaultInvoiceTransactionTypeId,
           t.ReturnPolicyId, t.EmailOnValidation, t.InvoiceEmail, COALESCE(t.IsBlocked, CAST(0 AS bit)) AS IsBlocked, t.BlockReason, t.Notes, t.RowVersion,
           -- Valorile efective (precedenta din 3.4).
           g.PriceListId AS GroupPriceListId,
           CAST(CASE WHEN t.CashOnly = 1 THEN 0 ELSE COALESCE(t.PaymentTermDays, g.PaymentTermDays, 30) END AS smallint) AS EffectivePaymentTermDays,
           COALESCE(t.PaymentMethodId, g.PaymentMethodId, @PaymentMethodId) AS EffectivePaymentMethodId,
           CAST(COALESCE(t.CreditCheckMode, g.CreditCheckMode, @Mode) AS tinyint) AS EffectiveCreditCheckMode,
           CAST(COALESCE(t.OverdueBlockDays, @Overdue) AS smallint) AS EffectiveOverdueBlockDays,
           @MaxTerm AS MaxPaymentTermDays, t.InvoiceSplitDays, t.PaymentScheduleTemplateId
    FROM core.Partner AS p
    LEFT JOIN sales.CustomerTerms AS t ON t.PartnerId = p.Id AND t.CompanyId = @CompanyId
    LEFT JOIN sales.CustomerGroup AS g ON g.Id = t.CustomerGroupId
    WHERE p.Id = @PartnerId;
END;
