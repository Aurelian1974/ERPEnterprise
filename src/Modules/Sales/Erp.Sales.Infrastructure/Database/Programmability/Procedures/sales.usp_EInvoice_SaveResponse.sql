CREATE OR ALTER PROCEDURE sales.usp_EInvoice_SaveResponse
    @CompanyId   int,
    @InvoiceId   bigint,
    @Attempt     smallint = NULL,
    @Status      tinyint,
    @UploadIndex bigint = NULL,
    @DownloadId  bigint = NULL,
    @Messages    nvarchar(max) = NULL,
    @SignedXml   nvarchar(max) = NULL,
    @UserId      int
AS
BEGIN
    -- Raspunsul unei incercari (02.03, V5 3.7): incarcata (2, indexul), validata (3, id-ul de descarcare si XML-ul semnat), respinsa (4, mesajele) sau eroare
    -- de transmitere (5). Fara incercare, cea mai recenta. Starea facturii urmeaza incercarea. Acelasi raspuns de doua ori nu schimba nimic (idempotent);
    -- o factura validata de ANAF nu mai trece in alta stare (52551). Intoarce numarul facturii si incercarea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @EStatus tinyint, @Number nvarchar(30);
    SELECT @EStatus = EInvoiceStatus, @Number = Number FROM sales.SalesInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @InvoiceId AND CompanyId = @CompanyId;
    IF @Number IS NULL
        THROW 52020, N'Factura nu există în firmă sau nu este validată.', 1;
    IF @Status NOT BETWEEN 2 AND 5
        THROW 52019, N'Starea răspunsului e-Factura este invalidă.', 1;

    DECLARE @Id bigint, @Current tinyint;
    SELECT TOP (1) @Id = Id, @Current = [Status], @Attempt = Attempt FROM sales.EInvoiceSubmission
    WHERE InvoiceId = @InvoiceId AND (@Attempt IS NULL OR Attempt = @Attempt) ORDER BY Attempt DESC;
    IF @Id IS NULL
        THROW 52020, N'Factura nu are o încărcare e-Factura pregătită.', 1;

    IF NOT (@Current = @Status AND (@UploadIndex IS NULL OR EXISTS (SELECT 1 FROM sales.EInvoiceSubmission WHERE Id = @Id AND UploadIndex = @UploadIndex)))
    BEGIN
        IF @EStatus = 3 AND @Status <> 3
            THROW 52551, N'Factura este deja validată de ANAF.', 1;

        UPDATE sales.EInvoiceSubmission
        SET [Status] = @Status, UploadIndex = ISNULL(@UploadIndex, UploadIndex), DownloadId = ISNULL(@DownloadId, DownloadId),
            SignedXml = ISNULL(@SignedXml, SignedXml), Messages = ISNULL(@Messages, Messages),
            SentAt = CASE WHEN @Status = 2 THEN ISNULL(SentAt, sysutcdatetime()) ELSE SentAt END,
            RespondedAt = CASE WHEN @Status IN (3, 4, 5) THEN sysutcdatetime() ELSE RespondedAt END
        WHERE Id = @Id;

        -- Starea facturii urmeaza doar incercarea cea mai recenta.
        IF NOT EXISTS (SELECT 1 FROM sales.EInvoiceSubmission WHERE InvoiceId = @InvoiceId AND Attempt > @Attempt)
            UPDATE i SET EInvoiceStatus = @Status, EInvoiceUploadIndex = ISNULL(s.UploadIndex, i.EInvoiceUploadIndex),
                         EInvoiceDownloadId = ISNULL(s.DownloadId, i.EInvoiceDownloadId), EInvoiceSentAt = ISNULL(s.SentAt, i.EInvoiceSentAt),
                         ModifiedAt = sysutcdatetime(), ModifiedBy = @UserId
            FROM sales.SalesInvoice AS i JOIN sales.EInvoiceSubmission AS s ON s.Id = @Id
            WHERE i.Id = @InvoiceId;
    END;

    SELECT @Number AS Number, @Attempt AS Attempt, i.EInvoiceStatus, i.EInvoiceUploadIndex
    FROM sales.SalesInvoice AS i WHERE i.Id = @InvoiceId;
END;
