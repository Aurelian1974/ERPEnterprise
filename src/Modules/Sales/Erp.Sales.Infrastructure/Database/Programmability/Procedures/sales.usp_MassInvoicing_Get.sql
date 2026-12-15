CREATE OR ALTER PROCEDURE sales.usp_MassInvoicing_Get
    @CompanyId int,
    @RunId     bigint = NULL
AS
BEGIN
    -- Rularile facturarii in masa (02.03, V5 3.5): cu @RunId, rularea si facturile ei; fara, ultimele 100 de rulari, fara facturi.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT TOP (CASE WHEN @RunId IS NULL THEN 100 ELSE 1 END) r.Id, r.UpToDate, r.Filters, r.AutoValidate, r.IsAutomatic,
           CAST(CASE WHEN r.[Status] = 3 THEN 1 ELSE 0 END AS bit) AS IsFinished, r.InvoiceCount, r.FailedCount, r.TotalAmountRon, r.StartedAt,
           u.DisplayName AS StartedByName, r.FinishedAt
    FROM sales.MassInvoicingRun AS r
    JOIN core.[User] AS u ON u.Id = r.StartedBy
    WHERE r.CompanyId = @CompanyId AND (@RunId IS NULL OR r.Id = @RunId)
    ORDER BY r.StartedAt DESC, r.Id DESC;

    SELECT it.Id, it.Seq, it.GroupKey, it.PartnerId, p.Name AS PartnerName, it.CurrencyCode, it.NoteCount, it.Amount, it.InvoiceId, i.Number AS InvoiceNumber,
           it.[Status], it.ErrorCode, it.ErrorMessage
    FROM sales.MassInvoicingRunItem AS it
    JOIN sales.MassInvoicingRun AS r ON r.Id = it.RunId
    JOIN core.Partner AS p ON p.Id = it.PartnerId
    LEFT JOIN sales.SalesInvoice AS i ON i.Id = it.InvoiceId
    WHERE it.RunId = @RunId AND r.CompanyId = @CompanyId
    ORDER BY it.Seq;
END;
