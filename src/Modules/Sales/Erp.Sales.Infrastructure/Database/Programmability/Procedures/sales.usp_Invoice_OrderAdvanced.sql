CREATE OR ALTER PROCEDURE sales.usp_Invoice_OrderAdvanced
    @CompanyId        int,
    @SalesOrderId     bigint,
    @ExcludeInvoiceId bigint = NULL
AS
BEGIN
    -- Totalul cu TVA al facturilor de avans ale comenzii (02.03, V5 3.3), ciorne si validate, fara factura data: avansul nou nu depaseste restul comenzii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT ISNULL(SUM(TotalAmount), 0)
    FROM sales.SalesInvoice
    WHERE CompanyId = @CompanyId AND AdvanceOrderId = @SalesOrderId AND InvoiceKind = 2 AND [Status] IN (1, 3, 4)
      AND (@ExcludeInvoiceId IS NULL OR Id <> @ExcludeInvoiceId);
END;
