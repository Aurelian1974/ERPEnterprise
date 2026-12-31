CREATE OR ALTER PROCEDURE purch.usp_SupplierTerms_Get
    @CompanyId int,
    @PartnerId int
AS
BEGIN
    -- Conditiile comerciale ale furnizorului in firma (02.04, A1 3.4). Furnizorul fara rand primeste valorile implicite si RowVersion NULL
    -- (nu se scrie nimic): moneda RON, plata la 30 de zile, livrarea in 7, OrderChannel 1 = email, neblocat, necritic. Partener inexistent: 53015.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId)
        THROW 53015, N'Furnizorul nu există.', 1;

    SELECT p.Id AS PartnerId, p.Name AS PartnerName,
           COALESCE(t.CurrencyCode, 'RON') AS CurrencyCode, COALESCE(t.PaymentTermDays, CAST(30 AS smallint)) AS PaymentTermDays, t.PaymentMethodId,
           COALESCE(t.LeadTimeDays, CAST(7 AS smallint)) AS LeadTimeDays, t.MinOrderAmount, t.Incoterm, t.IncotermPlace, t.TransportModeCode,
           t.TransactionNatureCode, t.DefaultWarehouseId, t.BuyerUserId, t.DefaultOrderTransactionTypeId, t.DefaultReceiptTransactionTypeId,
           t.DefaultInvoiceTransactionTypeId, COALESCE(t.OrderChannel, CAST(1 AS tinyint)) AS OrderChannel, t.OrderEmail, t.RequiresOrder,
           t.ReceiptTolerancePct, t.ReceiptMinShelfLifePct, COALESCE(t.IsBlocked, CAST(0 AS bit)) AS IsBlocked, t.BlockReason,
           COALESCE(t.IsCritical, CAST(0 AS bit)) AS IsCritical, t.Rating, t.Notes, t.RowVersion,
           t.ConfirmationRequired, COALESCE(t.AutoEmailSupplier, CAST(1 AS bit)) AS AutoEmailSupplier, p.Email AS PartnerEmail,
           t.DefaultItemVariantId, CAST(v.Code + N' · ' + v.Name AS nvarchar(400)) AS DefaultItemLabel
    FROM core.Partner AS p
    LEFT JOIN purch.SupplierTerms AS t ON t.PartnerId = p.Id AND t.CompanyId = @CompanyId
    LEFT JOIN core.ItemVariant AS v ON v.Id = t.DefaultItemVariantId
    WHERE p.Id = @PartnerId;
END;
