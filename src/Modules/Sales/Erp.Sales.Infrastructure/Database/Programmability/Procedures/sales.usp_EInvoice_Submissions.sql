CREATE OR ALTER PROCEDURE sales.usp_EInvoice_Submissions
    @CompanyId int,
    @InvoiceId bigint,
    @Attempt   smallint = NULL
AS
BEGIN
    -- Istoricul incarcarilor e-Factura ale facturii (02.03, V5 3.7), cea mai recenta prima; cu incercarea data, doar ea (cu XML-urile).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT s.Id, s.Attempt, s.[Status], s.UploadIndex, s.DownloadId, s.Messages, s.CreatedAt, u.DisplayName AS CreatedByName, s.SentAt, s.RespondedAt,
           CASE WHEN @Attempt IS NULL THEN NULL ELSE s.XmlContent END AS XmlContent, CASE WHEN @Attempt IS NULL THEN NULL ELSE s.SignedXml END AS SignedXml
    FROM sales.EInvoiceSubmission AS s
    JOIN core.[User] AS u ON u.Id = s.CreatedBy
    WHERE s.InvoiceId = @InvoiceId AND s.CompanyId = @CompanyId AND (@Attempt IS NULL OR s.Attempt = @Attempt)
    ORDER BY s.Attempt DESC;
END;
