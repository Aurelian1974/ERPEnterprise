CREATE OR ALTER PROCEDURE sales.usp_Invoice_CashTotal
    @CompanyId        int,
    @PartnerId        int,
    @DocDate          date,
    @ExcludeInvoiceId bigint
AS
BEGIN
    -- Totalul in lei al facturilor validate ale clientului din ziua data, cu plata numerar (Kind 1), fara factura data (V5 3.10, Legea 70/2015, 52530).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT CAST(ISNULL(SUM(i.TotalAmountRon), 0) AS decimal(19,4))
    FROM sales.SalesInvoice AS i JOIN core.PaymentMethod AS m ON m.Id = i.PaymentMethodId
    WHERE i.CompanyId = @CompanyId AND i.PartnerId = @PartnerId AND i.DocDate = @DocDate AND i.[Status] IN (3, 4) AND m.Kind = 1 AND i.Id <> @ExcludeInvoiceId;
END;
