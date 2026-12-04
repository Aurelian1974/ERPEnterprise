CREATE OR ALTER PROCEDURE sales.usp_Quote_Submit
    @CompanyId  int,
    @Id         bigint,
    @Number     nvarchar(30) = NULL,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Scoate oferta din ciorna (V3 4.2): numarul din seria OV la prima iesire (pastrat la urmatoarele), Aprobata (aprobarea pe valoare vine in V3.3).
    -- Doar ciorna (52201); linii de articol fara pret (52226). Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8), @Old nvarchar(30);
    SELECT @Status = [Status], @Current = RowVersion, @Old = Number FROM sales.SalesQuote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Oferta nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Oferta a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1
        THROW 52201, N'Doar o ofertă în ciornă se trimite spre aprobare.', 1;
    IF EXISTS (SELECT 1 FROM sales.SalesQuoteLine WHERE QuoteId = @Id AND LineKind = 1 AND UnitPrice IS NULL)
        THROW 52226, N'O linie nu are preț: scrieți-l sau adăugați-l în lista de prețuri.', 1;
    IF @Old IS NULL AND NULLIF(@Number, N'') IS NULL
        THROW 52019, N'Lipsește numărul ofertei.', 1;

    UPDATE sales.SalesQuote SET Number = ISNULL(@Old, @Number), [Status] = 5, SubmittedAt = SYSUTCDATETIME(), SubmittedBy = @UserId, ApprovedAt = SYSUTCDATETIME(),
        ApprovedBy = @UserId, ApprovedNetAmountRon = MaxNetAmountRon, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;
    SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesQuote WHERE Id = @Id;
END;
