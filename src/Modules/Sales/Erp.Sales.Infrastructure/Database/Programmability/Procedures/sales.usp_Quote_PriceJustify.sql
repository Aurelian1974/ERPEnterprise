CREATE OR ALTER PROCEDURE sales.usp_Quote_PriceJustify
    @CompanyId  int,
    @Id         bigint,
    @ReasonId   int = NULL,
    @Note       nvarchar(500) = NULL,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Motivul exceptiei de pret al ofertei (02.03, V2 3.9: pretul sub cost cere motiv de tip 6) si nota catre aprobator, pe oferta in ciorna. Motivul e
    -- activ si de tip 6 (52013); lipsa (52020); versiune diferita (52017); alta stare (52201).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Current binary(8), @Status tinyint;
    SELECT @Current = RowVersion, @Status = [Status] FROM sales.SalesQuote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Current IS NULL
        THROW 52020, N'Oferta nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Oferta a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (1, 5, 6)
        THROW 52201, N'Motivul excepției de preț se scrie pe oferta în ciornă, aprobată sau trimisă (înaintea reviziei).', 1;
    IF @ReasonId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.ReasonCode WHERE Id = @ReasonId AND Kind = 6 AND IsActive = 1)
        THROW 52013, N'Motivul excepției de preț nu există sau nu e de tipul „excepție de preț”.', 1;

    UPDATE sales.SalesQuote SET PriceReasonId = @ReasonId, PriceNote = NULLIF(LTRIM(RTRIM(@Note)), N''), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    SELECT Id, RowVersion FROM sales.SalesQuote WHERE Id = @Id;
END;
