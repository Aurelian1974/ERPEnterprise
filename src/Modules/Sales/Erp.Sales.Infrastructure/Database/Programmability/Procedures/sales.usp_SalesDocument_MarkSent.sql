CREATE OR ALTER PROCEDURE sales.usp_SalesDocument_MarkSent
    @CompanyId    int,
    @DocumentType tinyint,
    @Id           bigint,
    @Channel      tinyint,
    @Recipient    nvarchar(254) = NULL,
    @AttachmentId int = NULL,
    @UserId       int
AS
BEGIN
    -- Jurnalul trimiterii confirmarii comenzii (2), a proformei (3) sau a facturii (6) catre client (V3 3.7, 3.11, V5.6), fara schimbarea starii;
    -- documentul isi schimba versiunea (ModifiedAt). Comanda trebuie sa fie confirmata, proforma emisa sau achitata, factura validata (52201).
    -- Factura trimisa pe email (canalul 1) retine ultima adresa si ora (EmailedAt, EmailTo). Lipsa (52020).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Revision smallint = 0;
    IF @DocumentType = 2
        SELECT @Status = [Status], @Revision = Revision FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    ELSE IF @DocumentType = 3
        SELECT @Status = [Status] FROM sales.SalesProforma WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    ELSE IF @DocumentType = 6
        SELECT @Status = [Status] FROM sales.SalesInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Documentul nu există în firmă.', 1;
    IF (@DocumentType = 2 AND @Status NOT IN (3, 4, 9)) OR (@DocumentType = 3 AND @Status NOT IN (2, 3, 9)) OR (@DocumentType = 6 AND @Status NOT IN (3, 4, 8))
        THROW 52201, N'Se trimite doar o comandă confirmată, o proformă emisă sau o factură validată.', 1;

    INSERT INTO sales.SalesDocumentSend (CompanyId, DocumentType, DocumentId, Revision, Channel, Recipient, SentBy, AttachmentId)
    VALUES (@CompanyId, @DocumentType, @Id, @Revision, @Channel, @Recipient, @UserId, @AttachmentId);

    IF @DocumentType = 2
        UPDATE sales.SalesOrder SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    ELSE IF @DocumentType = 3
        UPDATE sales.SalesProforma SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    ELSE
        UPDATE sales.SalesInvoice
        SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId,
            EmailedAt = CASE WHEN @Channel = 1 THEN SYSUTCDATETIME() ELSE EmailedAt END,
            EmailTo = CASE WHEN @Channel = 1 THEN @Recipient ELSE EmailTo END
        WHERE Id = @Id;
    COMMIT;

    IF @DocumentType = 2
        SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesOrder WHERE Id = @Id;
    ELSE IF @DocumentType = 3
        SELECT Id, Number, [Status], CAST(0 AS smallint) AS Revision, RowVersion FROM sales.SalesProforma WHERE Id = @Id;
    ELSE
        SELECT Id, Number, [Status], CAST(0 AS smallint) AS Revision, RowVersion FROM sales.SalesInvoice WHERE Id = @Id;
END;
