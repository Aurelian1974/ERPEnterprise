CREATE OR ALTER PROCEDURE sales.usp_Quote_RecordAcceptance
    @CompanyId         int,
    @Id                bigint,
    @AcceptedAt        date = NULL,
    @AcceptedByContact nvarchar(150) = NULL,
    @AcceptanceRef     nvarchar(50) = NULL,
    @Lines             nvarchar(max),
    @Today             date,
    @RowVersion        binary(8),
    @UserId            int
AS
BEGIN
    -- Acceptarea clientului (V3 4.3): doar oferta trimisa (52201), in valabilitate (52200). @Lines: [{ "LineId", "IsAccepted", "AcceptedQty" }]; liniile
    -- nepomenite raman neacceptate, cantitatea acceptata e implicit cea ofertata si nu o depaseste (52019); cel mult o alternativa pe grup (52217) si cel
    -- putin o linie de articol acceptata (52019). Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8), @Valid date;
    SELECT @Status = [Status], @Current = RowVersion, @Valid = ValidUntil FROM sales.SalesQuote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Oferta nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Oferta a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status = 11 OR (@Status = 6 AND @Valid < @Today)
        THROW 52200, N'Oferta a expirat; nu se mai acceptă. Prelungiți-o printr-o revizie.', 1;
    IF @Status <> 6
        THROW 52201, N'Doar o ofertă trimisă se acceptă.', 1;

    DECLARE @A TABLE (LineId bigint NOT NULL PRIMARY KEY, IsAccepted bit NOT NULL, AcceptedQty decimal(19,6) NULL);
    INSERT INTO @A
    SELECT LineId, ISNULL(IsAccepted, 0), AcceptedQty
    FROM OPENJSON(@Lines) WITH (LineId bigint '$.LineId', IsAccepted bit '$.IsAccepted', AcceptedQty decimal(19,6) '$.AcceptedQty');

    IF EXISTS (SELECT 1 FROM @A AS a WHERE NOT EXISTS (SELECT 1 FROM sales.SalesQuoteLine AS l WHERE l.Id = a.LineId AND l.QuoteId = @Id))
        THROW 52018, N'O linie acceptată nu este a ofertei.', 1;
    IF EXISTS (SELECT 1 FROM @A AS a JOIN sales.SalesQuoteLine AS l ON l.Id = a.LineId
               WHERE a.IsAccepted = 1 AND l.LineKind = 1 AND (a.AcceptedQty <= 0 OR a.AcceptedQty > l.Qty))
        THROW 52019, N'Cantitatea acceptată este între 0 și cantitatea ofertată.', 1;
    IF EXISTS (SELECT 1 FROM @A AS a JOIN sales.SalesQuoteLine AS l ON l.Id = a.LineId
               WHERE a.IsAccepted = 1 AND l.AlternativeGroup IS NOT NULL GROUP BY l.AlternativeGroup HAVING COUNT(*) > 1)
        THROW 52217, N'Din același grup de alternative se acceptă cel mult una.', 1;
    IF NOT EXISTS (SELECT 1 FROM @A AS a JOIN sales.SalesQuoteLine AS l ON l.Id = a.LineId WHERE a.IsAccepted = 1 AND l.LineKind = 1)
        THROW 52019, N'Acceptarea are cel puțin o linie de articol acceptată.', 1;

    UPDATE l SET IsAccepted = CASE WHEN l.LineKind = 1 THEN ISNULL(a.IsAccepted, 0) END,
                 AcceptedQty = CASE WHEN l.LineKind = 1 AND a.IsAccepted = 1 THEN ISNULL(a.AcceptedQty, l.Qty) END
    FROM sales.SalesQuoteLine AS l LEFT JOIN @A AS a ON a.LineId = l.Id
    WHERE l.QuoteId = @Id;

    UPDATE sales.SalesQuote SET [Status] = 7, AcceptedAt = ISNULL(@AcceptedAt, @Today), AcceptedByContact = NULLIF(LTRIM(RTRIM(@AcceptedByContact)), N''),
        AcceptanceRef = NULLIF(LTRIM(RTRIM(@AcceptanceRef)), N''), AcceptanceRecordedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;
    SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesQuote WHERE Id = @Id;
END;
