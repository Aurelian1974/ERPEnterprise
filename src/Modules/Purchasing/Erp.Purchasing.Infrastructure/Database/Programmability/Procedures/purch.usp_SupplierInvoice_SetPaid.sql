CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_SetPaid
    @InvoiceId bigint,
    @PaidAt    date
AS
BEGIN
    -- SP-25, exceptie: unificare sau consumator de eveniment: lucreaza declarat pe toate firmele.
    -- Consumatorul FacturaAchitata (02.04 A7 3.7): data achitarii facturii de furnizor sau NULL la redeschidere. Idempotent; o factura necunoscuta e ignorata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE purch.SupplierInvoice SET PaidAt = @PaidAt
    WHERE Id = @InvoiceId AND (PaidAt IS NULL AND @PaidAt IS NOT NULL OR PaidAt IS NOT NULL AND @PaidAt IS NULL OR PaidAt <> @PaidAt);
END;
GO
