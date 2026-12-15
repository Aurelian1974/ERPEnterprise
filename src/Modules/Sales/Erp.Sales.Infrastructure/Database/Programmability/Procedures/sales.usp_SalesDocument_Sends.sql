CREATE OR ALTER PROCEDURE sales.usp_SalesDocument_Sends
    @CompanyId    int,
    @DocumentType tinyint,
    @Id           bigint
AS
BEGIN
    -- Trimiterile unui document de vanzare (V3 3.7), cea mai recenta prima.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT s.Id, s.Revision, s.Channel, s.Recipient, s.SentAt, s.SentBy, u.DisplayName AS SentByName, s.AttachmentId
    FROM sales.SalesDocumentSend AS s JOIN core.[User] AS u ON u.Id = s.SentBy
    WHERE s.CompanyId = @CompanyId AND s.DocumentType = @DocumentType AND s.DocumentId = @Id
    ORDER BY s.SentAt DESC, s.Id DESC;
END;
