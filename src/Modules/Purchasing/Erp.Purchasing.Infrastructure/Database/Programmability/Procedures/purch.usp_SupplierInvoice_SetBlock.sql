CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_SetBlock
    @CompanyId int,
    @InvoiceId bigint,
    @Reason    tinyint = NULL
AS
BEGIN
    -- Motivul blocarii la plata (02.04, A5 3.2): 1 diferente nedecise, 2 aprobare in curs, 3 nota de credit asteptata, 4 manual; NULL deblocheaza. Partida F3 urmeaza
    -- prin PlataFacturiiFurnizorBlocata (outbox). Lipsa: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE purch.SupplierInvoice SET PaymentBlockReason = @Reason WHERE Id = @InvoiceId AND CompanyId = @CompanyId;
    IF @@ROWCOUNT = 0
        THROW 53017, N'Factura nu există.', 1;
END;
