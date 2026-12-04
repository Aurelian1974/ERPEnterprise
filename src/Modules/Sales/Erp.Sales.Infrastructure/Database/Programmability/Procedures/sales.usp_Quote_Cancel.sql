CREATE OR ALTER PROCEDURE sales.usp_Quote_Cancel
    @CompanyId  int,
    @Id         bigint,
    @ReasonId   int = NULL,
    @Note       nvarchar(500) = NULL,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Anuleaza oferta (V3 3.2): nu dintr-o stare finala (Inchisa, Anulata, Pierduta, Expirata: 52201), cu motiv activ de tip 7 (52013); nota ceruta de motiv
    -- (52013). Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.SalesQuote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Oferta nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Oferta a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status IN (4, 9, 10, 11)
        THROW 52201, N'Oferta este deja închisă, anulată, pierdută sau expirată.', 1;
    DECLARE @RequiresNote bit = (SELECT RequiresNote FROM sales.ReasonCode WHERE Id = @ReasonId AND Kind = 7 AND IsActive = 1);
    IF @RequiresNote IS NULL OR (@RequiresNote = 1 AND NULLIF(LTRIM(RTRIM(@Note)), N'') IS NULL)
        THROW 52013, N'Alegeți motivul anulării (și completați nota, dacă motivul o cere).', 1;

    UPDATE sales.SalesQuote SET [Status] = 9, CancelledAt = SYSUTCDATETIME(), CancelReasonId = @ReasonId, CancelNote = NULLIF(LTRIM(RTRIM(@Note)), N''),
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;
    SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesQuote WHERE Id = @Id;
END;
