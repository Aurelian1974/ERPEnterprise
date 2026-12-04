CREATE OR ALTER PROCEDURE sales.usp_OrderImport_Save
    @CompanyId    int,
    @Format       tinyint,
    @ProfileId    int = NULL,
    @FileName     nvarchar(260),
    @AttachmentId int = NULL,
    @Messages     nvarchar(max),
    @UserId       int
AS
BEGIN
    -- Scrie importul (02.03, V3 3.10): fisierul, mesajele cu clientul gasit si starea lor, liniile cu potrivirea. @Messages: [{ MessageNo, CustomerOrderRef,
    -- CustomerOrderDate, BuyerFiscalCode, BuyerGln, DeliveryGln, PartnerId, DeliveryPointId, RequestedDate, Status, ErrorText, Lines: [{ LineNo, OurCode,
    -- Gtin, CustomerCode, Name, UomCode, Qty, UnitPrice, RequestedDate, ItemVariantId, UomId, MatchStatus, MatchStep }] }]. Intoarce importul, apoi
    -- mesajele si liniile cu identificatorii lor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    INSERT INTO sales.SalesOrderImport (CompanyId, Format, ProfileId, FileName, AttachmentId, ImportedBy)
    VALUES (@CompanyId, @Format, @ProfileId, @FileName, @AttachmentId, @UserId);
    DECLARE @ImportId bigint = SCOPE_IDENTITY();

    INSERT INTO sales.SalesOrderImportMessage (ImportId, MessageNo, CustomerOrderRef, CustomerOrderDate, BuyerFiscalCode, BuyerGln, DeliveryGln, PartnerId,
        DeliveryPointId, RequestedDate, [Status], ErrorText)
    SELECT @ImportId, m.MessageNo, m.CustomerOrderRef, m.CustomerOrderDate, m.BuyerFiscalCode, m.BuyerGln, m.DeliveryGln, m.PartnerId, m.DeliveryPointId,
           m.RequestedDate, m.[Status], m.ErrorText
    FROM OPENJSON(@Messages) WITH (MessageNo smallint, CustomerOrderRef nvarchar(50), CustomerOrderDate date, BuyerFiscalCode nvarchar(30), BuyerGln nvarchar(20),
        DeliveryGln nvarchar(20), PartnerId int, DeliveryPointId int, RequestedDate date, [Status] tinyint, ErrorText nvarchar(1000)) AS m;

    INSERT INTO sales.SalesOrderImportLine (MessageId, [LineNo], OurCode, Gtin, CustomerCode, [Name], UomCode, Qty, UnitPrice, RequestedDate, ItemVariantId, UomId,
        MatchStatus, MatchStep)
    SELECT msg.Id, l.[LineNo], l.OurCode, l.Gtin, l.CustomerCode, l.[Name], l.UomCode, l.Qty, l.UnitPrice, l.RequestedDate, l.ItemVariantId, l.UomId, l.MatchStatus,
           l.MatchStep
    FROM OPENJSON(@Messages) WITH (MessageNo smallint, Lines nvarchar(max) AS JSON) AS m
    JOIN sales.SalesOrderImportMessage AS msg ON msg.ImportId = @ImportId AND msg.MessageNo = m.MessageNo
    CROSS APPLY OPENJSON(m.Lines) WITH ([LineNo] smallint, OurCode nvarchar(50), Gtin nvarchar(20), CustomerCode nvarchar(50), [Name] nvarchar(300),
        UomCode nvarchar(10), Qty decimal(19,6), UnitPrice decimal(19,6), RequestedDate date, ItemVariantId int, UomId int, MatchStatus tinyint,
        MatchStep tinyint) AS l;
    COMMIT;

    SELECT @ImportId AS ImportId;
    SELECT m.Id, m.MessageNo FROM sales.SalesOrderImportMessage AS m WHERE m.ImportId = @ImportId ORDER BY m.MessageNo;
    SELECT l.Id, l.MessageId, l.[LineNo] FROM sales.SalesOrderImportLine AS l JOIN sales.SalesOrderImportMessage AS m ON m.Id = l.MessageId
    WHERE m.ImportId = @ImportId ORDER BY l.MessageId, l.[LineNo];
END;
