CREATE OR ALTER PROCEDURE sales.usp_MassInvoicing_SetItem
    @CompanyId    int,
    @ItemId       bigint,
    @Status       tinyint,
    @InvoiceId    bigint = NULL,
    @ErrorCode    varchar(60) = NULL,
    @ErrorMessage nvarchar(500) = NULL
AS
BEGIN
    -- Rezultatul unei facturi propuse (02.03, V5 3.5): creata, validata sau esuata, cu factura sau cu eroarea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    UPDATE it SET [Status] = @Status, InvoiceId = ISNULL(@InvoiceId, it.InvoiceId), ErrorCode = @ErrorCode, ErrorMessage = @ErrorMessage
    FROM sales.MassInvoicingRunItem AS it JOIN sales.MassInvoicingRun AS r ON r.Id = it.RunId
    WHERE it.Id = @ItemId AND r.CompanyId = @CompanyId;
END;
