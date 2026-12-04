CREATE OR ALTER PROCEDURE sales.usp_Quote_MarkSent
    @CompanyId    int,
    @Id           bigint,
    @Channel      tinyint,
    @Recipient    nvarchar(254) = NULL,
    @AttachmentId int = NULL,
    @Today        date,
    @RowVersion   binary(8) = NULL,
    @UserId       int
AS
BEGIN
    -- Jurnalul trimiterii (V3 3.7): din Aprobata sau Trimisa (retrimitere), in valabilitate (52200); oferta devine Trimisa, urmarirea se propune peste
    -- QuoteFollowUpDays daca nu e scrisa. @RowVersion NULL = trimitere in aceeasi tranzactie cu operatia care a pregatit-o (aprobare, revizie).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8), @Valid date, @Revision smallint;
    SELECT @Status = [Status], @Current = RowVersion, @Valid = ValidUntil, @Revision = Revision
    FROM sales.SalesQuote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Oferta nu există în firmă.', 1;
    IF @RowVersion IS NOT NULL AND @Current <> @RowVersion
        THROW 52017, N'Oferta a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (5, 6)
        THROW 52201, N'Doar o ofertă aprobată sau trimisă se trimite clientului.', 1;
    IF @Valid < @Today
        THROW 52200, N'Valabilitatea ofertei a expirat; prelungiți-o printr-o revizie.', 1;
    IF ISNULL(@Channel, 0) NOT IN (1, 2, 3)
        THROW 52019, N'Canalul trimiterii nu este valid.', 1;

    INSERT INTO sales.SalesDocumentSend (CompanyId, DocumentType, DocumentId, Revision, Channel, Recipient, SentBy, AttachmentId)
    VALUES (@CompanyId, 1, @Id, @Revision, @Channel, @Recipient, @UserId, @AttachmentId);

    DECLARE @FollowUp smallint = ISNULL((SELECT QuoteFollowUpDays FROM sales.SalesSettings WHERE CompanyId = @CompanyId), 7);
    UPDATE sales.SalesQuote SET [Status] = 6, SentAt = SYSUTCDATETIME(), SentBy = @UserId,
        NextFollowUpDate = CASE WHEN NextFollowUpDate IS NULL OR NextFollowUpDate < @Today THEN DATEADD(day, @FollowUp, @Today) ELSE NextFollowUpDate END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;
    SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesQuote WHERE Id = @Id;
END;
