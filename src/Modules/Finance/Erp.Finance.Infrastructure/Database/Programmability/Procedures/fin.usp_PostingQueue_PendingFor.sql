CREATE OR ALTER PROCEDURE fin.usp_PostingQueue_PendingFor
    @CompanyId           int,
    @SourceDocumentType  varchar(50),
    @SourceDocumentId    bigint
AS
BEGIN
    -- Motivul pentru care documentul original al unei stornari asteapta in coada (C2 4.2); fara rand daca nu asteapta. La linia de extras, la reevaluare si la
    -- efect desfacerea are acelasi document cu originalul: randurile desfacerilor lui nu se numara, altfel o desfacere s-ar astepta pe ea insasi sau pe alta
    -- desfacere a aceluiasi document, la nesfarsit. Starea randului (PostingQueue.Status): 1 in asteptare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (1) Reason FROM fin.PostingQueue
    WHERE CompanyId = @CompanyId AND Status = 1 AND SourceDocumentType = @SourceDocumentType AND SourceDocumentId = @SourceDocumentId
      AND NOT (ISNULL(JSON_VALUE(Payload, '$.isReversal'), N'false') = N'true'
               AND ISNULL(JSON_VALUE(Payload, '$.reversedDocumentId'), N'') = CAST(@SourceDocumentId AS nvarchar(20)))
    ORDER BY Id;
END;
