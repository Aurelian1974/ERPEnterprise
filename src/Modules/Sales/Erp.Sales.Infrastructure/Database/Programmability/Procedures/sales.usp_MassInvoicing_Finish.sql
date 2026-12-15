CREATE OR ALTER PROCEDURE sales.usp_MassInvoicing_Finish
    @CompanyId int,
    @RunId     bigint
AS
BEGIN
    -- Incheie rularea (02.03, V5 3.5): numarul facturilor create si esuate, totalul lor in lei, ora de sfarsit.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    UPDATE r SET [Status] = 3, FinishedAt = SYSUTCDATETIME(),
        InvoiceCount = (SELECT COUNT(*) FROM sales.MassInvoicingRunItem WHERE RunId = r.Id AND [Status] IN (2, 3)),
        FailedCount = (SELECT COUNT(*) FROM sales.MassInvoicingRunItem WHERE RunId = r.Id AND [Status] = 5),
        TotalAmountRon = ISNULL((SELECT SUM(i.TotalAmountRon) FROM sales.MassInvoicingRunItem AS it JOIN sales.SalesInvoice AS i ON i.Id = it.InvoiceId
                                 WHERE it.RunId = r.Id AND it.[Status] IN (2, 3)), 0)
    FROM sales.MassInvoicingRun AS r
    WHERE r.Id = @RunId AND r.CompanyId = @CompanyId;
END;
