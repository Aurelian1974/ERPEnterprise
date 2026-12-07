CREATE OR ALTER PROCEDURE sales.usp_PenaltyInvoice_Link
    @CompanyId             int,
    @InvoiceId             bigint,
    @PenaltyCalculationId  int,
    @PartnerId             int,
    @CurrencyCode          char(3),
    @UserId                int
AS
BEGIN
    -- Leaga ciorna facturii de penalitati de calculul Finantelor (F3 4.7 pasul 3), pe partener si moneda; indexul unic opreste a doua factura.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    INSERT INTO sales.PenaltyInvoice (InvoiceId, CompanyId, PenaltyCalculationId, PartnerId, CurrencyCode, CreatedBy)
    VALUES (@InvoiceId, @CompanyId, @PenaltyCalculationId, @PartnerId, @CurrencyCode, @UserId);
END;
