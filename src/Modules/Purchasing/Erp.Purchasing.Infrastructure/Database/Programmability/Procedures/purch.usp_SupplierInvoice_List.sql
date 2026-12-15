CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_List
    @CompanyId int,
    @Status    tinyint = NULL,
    @PartnerId int = NULL,
    @From      date = NULL,
    @To        date = NULL
AS
BEGIN
    -- Facturile de furnizor ale firmei (02.04, A5 11, a5-03), cele mai noi intai; filtrabile pe stare, furnizor si perioada (data facturii).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (1000) i.Id, i.DocKind, i.Number, i.SupplierDocNo, i.PartnerId, p.Name AS PartnerName, i.DocumentDate, i.AccountingDate, i.[Status], i.CurrencyCode,
           i.NetAmount, i.TotalAmount, i.TotalAmountRon, i.MatchStatus, i.ApprovalStatus, i.PaymentBlockReason, i.EInvoiceStatus, t.Code AS TransactionCode, i.RowVersion
    FROM purch.SupplierInvoice AS i
    JOIN core.Partner AS p ON p.Id = i.PartnerId
    JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
    WHERE i.CompanyId = @CompanyId AND (@Status IS NULL OR i.[Status] = @Status) AND (@PartnerId IS NULL OR i.PartnerId = @PartnerId)
      AND (@From IS NULL OR i.DocumentDate >= @From) AND (@To IS NULL OR i.DocumentDate <= @To)
    ORDER BY i.DocumentDate DESC, i.Id DESC;
END;
