CREATE OR ALTER PROCEDURE sales.usp_EInvoice_MarkLate
    @CompanyId int,
    @Today     date
AS
BEGIN
    -- Facturile netrimise, respinse sau cu eroare al caror termen de transmitere a trecut trec in Intarziata (02.03, V5 3.7); intoarce facturile schimbate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    UPDATE sales.SalesInvoice SET EInvoiceStatus = 6, ModifiedAt = sysutcdatetime()
    OUTPUT inserted.Id AS InvoiceId, inserted.Number, inserted.EInvoiceUploadIndex AS UploadIndex
    WHERE CompanyId = @CompanyId AND Number IS NOT NULL AND EInvoiceStatus IN (1, 4, 5) AND EInvoiceDeadline < @Today;
END;
