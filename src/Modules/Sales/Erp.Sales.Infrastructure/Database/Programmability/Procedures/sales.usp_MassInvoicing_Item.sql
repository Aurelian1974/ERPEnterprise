CREATE OR ALTER PROCEDURE sales.usp_MassInvoicing_Item
    @CompanyId int,
    @ItemId    bigint
AS
BEGIN
    -- O factura propusa a rularii (02.03, V5 3.5), cu avizele ei si validarea automata a rularii, blocata pana la sfarsitul tranzactiei (o singura generare).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT it.Id, it.RunId, it.[Status], it.NoteIds, r.AutoValidate, it.InvoiceId
    FROM sales.MassInvoicingRunItem AS it WITH (UPDLOCK, HOLDLOCK)
    JOIN sales.MassInvoicingRun AS r ON r.Id = it.RunId
    WHERE it.Id = @ItemId AND r.CompanyId = @CompanyId;
END;
