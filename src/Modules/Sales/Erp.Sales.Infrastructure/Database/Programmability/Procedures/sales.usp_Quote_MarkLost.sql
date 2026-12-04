CREATE OR ALTER PROCEDURE sales.usp_Quote_MarkLost
    @CompanyId           int,
    @Id                  bigint,
    @ReasonId            int = NULL,
    @CompetitorName      nvarchar(150) = NULL,
    @CompetitorPriceNote nvarchar(500) = NULL,
    @RowVersion          binary(8),
    @UserId              int
AS
BEGIN
    -- Oferta pierduta (V3 4.3): din Trimisa sau Acceptata (52201), cu motiv activ de tip 1 (52204). Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.SalesQuote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Oferta nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Oferta a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (6, 7)
        THROW 52201, N'Doar o ofertă trimisă sau acceptată se marchează pierdută.', 1;
    IF @ReasonId IS NULL OR NOT EXISTS (SELECT 1 FROM sales.ReasonCode WHERE Id = @ReasonId AND Kind = 1 AND IsActive = 1)
        THROW 52204, N'Alegeți motivul pierderii ofertei.', 1;

    UPDATE sales.SalesQuote SET [Status] = 10, LostAt = SYSUTCDATETIME(), LostReasonId = @ReasonId, CompetitorName = NULLIF(LTRIM(RTRIM(@CompetitorName)), N''),
        CompetitorPriceNote = NULLIF(LTRIM(RTRIM(@CompetitorPriceNote)), N''), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;
    SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesQuote WHERE Id = @Id;
END;
