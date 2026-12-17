CREATE OR ALTER PROCEDURE core.usp_EmailMessage_Get
    @Id int
AS
BEGIN
    -- SP-25, exceptie: lucrator de sistem sau operatie a instalarii: prelucreaza randurile tuturor firmelor.
    -- Mesajul de trimis si atasamentele lui (Worker-ul, 02.01, 4.7).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT m.Id, m.CompanyId, m.ToAddress, m.CcAddress, m.Subject, m.Body, m.IsHtml, m.Status, m.BodyProtected,
        CAST(CASE WHEN m.ExpiresAt <= SYSUTCDATETIME() THEN 1 ELSE 0 END AS bit) AS IsExpired
    FROM core.EmailMessage AS m WHERE m.Id = @Id;
    SELECT a.AttachmentId FROM core.EmailMessageAttachment AS a WHERE a.EmailMessageId = @Id ORDER BY a.AttachmentId;
END;
