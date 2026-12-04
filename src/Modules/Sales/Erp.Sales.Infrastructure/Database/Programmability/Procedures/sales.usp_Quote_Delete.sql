CREATE OR ALTER PROCEDURE sales.usp_Quote_Delete
    @CompanyId  int,
    @Id         bigint,
    @RowVersion binary(8)
AS
BEGIN
    -- Sterge o ciorna fara numar (V3 3.2); numerotata sau mai departe: 52201. Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Number nvarchar(30), @Current binary(8);
    SELECT @Status = [Status], @Number = Number, @Current = RowVersion FROM sales.SalesQuote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Oferta nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Oferta a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1 OR @Number IS NOT NULL
        THROW 52201, N'Doar o ciornă fără număr se șterge; oferta numerotată se anulează.', 1;

    DELETE s FROM sales.SalesQuoteSchedule AS s JOIN sales.SalesQuoteLine AS l ON l.Id = s.LineId WHERE l.QuoteId = @Id;
    UPDATE sales.SalesQuoteLine SET ParentLineId = NULL WHERE QuoteId = @Id AND ParentLineId IS NOT NULL;
    DELETE FROM sales.SalesQuoteLine WHERE QuoteId = @Id;
    DELETE FROM sales.SalesQuote WHERE Id = @Id;
    COMMIT;
END;
