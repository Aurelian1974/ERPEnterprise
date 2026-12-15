CREATE OR ALTER PROCEDURE sales.usp_PenaltyInvoice_Find
    @CompanyId             int,
    @PenaltyCalculationId  int = NULL,
    @PartnerId             int = NULL,
    @CurrencyCode          char(3) = NULL,
    @InvoiceId             bigint = NULL
AS
BEGIN
    -- Legatura facturii de penalitati (F3 4.7 pasul 3): dupa calcul, partener si moneda (reluarea evenimentului) sau dupa factura (validarea ei).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT InvoiceId, PenaltyCalculationId
    FROM sales.PenaltyInvoice
    WHERE CompanyId = @CompanyId
      AND ((@InvoiceId IS NOT NULL AND InvoiceId = @InvoiceId)
        OR (@InvoiceId IS NULL AND PenaltyCalculationId = @PenaltyCalculationId AND PartnerId = @PartnerId AND CurrencyCode = @CurrencyCode));
END;
