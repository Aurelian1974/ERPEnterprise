CREATE OR ALTER PROCEDURE sales.usp_Invoice_List
    @CompanyId int,
    @UserId    int,
    @Today     date,
    @Status    tinyint = NULL,
    @PartnerId int = NULL,
    @Search    nvarchar(50) = NULL,
    @From      date = NULL,
    @To        date = NULL,
    @Kind      tinyint = NULL,
    @Credit    bit = NULL,
    @Approval  tinyint = NULL
AS
BEGIN
    -- Facturile firmei (02.03, V5 3.1, ecranul v5-01), pe portofoliul utilizatorului; cele mai noi primele (cel mult 500). Cautarea dupa numar nu tine cont
    -- de majuscule (NumberKey, SQL-24; V5-A12), dupa client sau dupa referinta clientului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    DECLARE @Key nvarchar(50) = UPPER(@Search);
    SELECT TOP (500) i.Id, i.Number, i.DocDate, tt.Code AS TransactionCode, i.InvoiceKind, i.PartnerId, pa.Name AS PartnerName, i.CurrencyCode, i.NetAmount,
           i.VatAmount, i.TotalAmount, i.AmountDue, i.TotalAmountRon, i.DueDate, i.[Status], i.EInvoiceStatus, i.EInvoiceDeadline, i.IsReversal, i.CreditKind, i.ApprovalStatus,
           rv.Number AS ReversedInvoiceNumber, rc.Name AS ReasonName
    FROM sales.SalesInvoice AS i
    JOIN core.TransactionType AS tt ON tt.Id = i.TransactionTypeId
    JOIN core.Partner AS pa ON pa.Id = i.PartnerId
    LEFT JOIN sales.SalesInvoice AS rv ON rv.Id = i.ReversedInvoiceId
    LEFT JOIN sales.ReasonCode AS rc ON rc.Id = i.ReasonId
    WHERE i.CompanyId = @CompanyId AND (@Status IS NULL OR i.[Status] = @Status) AND (@PartnerId IS NULL OR i.PartnerId = @PartnerId)
      AND (@Credit IS NULL OR i.IsReversal = @Credit) AND (@Approval IS NULL OR i.ApprovalStatus = @Approval)
      AND (@Kind IS NULL OR i.InvoiceKind = @Kind) AND (@From IS NULL OR i.DocDate >= @From) AND (@To IS NULL OR i.DocDate <= @To)
      AND (@Search IS NULL OR i.NumberKey LIKE N'%' + @Key + N'%' OR pa.Name LIKE N'%' + @Search + N'%' OR i.CustomerOrderRef LIKE N'%' + @Search + N'%')
      AND (@Scope = 1 OR i.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today)))
    ORDER BY i.DocDate DESC, i.Id DESC;
END;
