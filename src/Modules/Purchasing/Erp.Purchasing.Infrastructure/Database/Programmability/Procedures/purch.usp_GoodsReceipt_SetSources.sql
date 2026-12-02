CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_SetSources
    @CompanyId int,
    @Id        bigint,
    @Rows      nvarchar(max)
AS
BEGIN
    -- Inregistreaza sursele liniilor unui NIR generat (02.04, A4 4.2 pasul 3): @Rows = tablou JSON {LineId, SourceDocumentType, SourceDocumentId, SourceLineId}. Se apeleaza
    -- o singura data, la generare, dupa salvarea liniilor; doar pentru o ciorna din firma data.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM purch.GoodsReceipt WHERE Id = @Id AND CompanyId = @CompanyId AND [Status] IN (1, 2))
        THROW 53301, N'NIR-ul nu se mai poate modifica în starea lui actuală.', 1;

    INSERT INTO purch.GoodsReceiptLineSource (LineId, SourceDocumentType, SourceDocumentId, SourceLineId)
    SELECT x.LineId, x.SourceDocumentType, x.SourceDocumentId, x.SourceLineId
    FROM OPENJSON(@Rows) WITH (LineId bigint '$.LineId', SourceDocumentType varchar(40) '$.SourceDocumentType', SourceDocumentId bigint '$.SourceDocumentId',
        SourceLineId bigint '$.SourceLineId') AS x
    WHERE EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS l WHERE l.Id = x.LineId AND l.ReceiptId = @Id);
END;
