CREATE OR ALTER PROCEDURE sales.usp_DraftDocument_PriceJustify
    @CompanyId    int,
    @DocumentType tinyint,
    @Id           bigint,
    @ReasonId     int = NULL,
    @Note         nvarchar(500) = NULL,
    @RowVersion   binary(8),
    @UserId       int
AS
BEGIN
    -- Motivul exceptiei de pret (02.03, V2 3.9: pretul sub cost cere motiv de tip 6) si nota catre aprobator pe proforma (DocumentType 3) sau factura
    -- fara sursa (6) in ciorna. Motivul e activ si de tip 6 (52013); lipsa (52020); versiune diferita (52017); dupa ciorna (52201).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @DocumentType NOT IN (3, 6)
        THROW 52019, N'Motivul excepției de preț se scrie aici doar pe proformă sau factură.', 1;

    DECLARE @Current binary(8), @Status tinyint;
    IF @DocumentType = 3
        SELECT @Current = RowVersion, @Status = [Status] FROM sales.SalesProforma WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    ELSE
        SELECT @Current = RowVersion, @Status = [Status] FROM sales.SalesInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Current IS NULL
        THROW 52020, N'Documentul nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Documentul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1
        THROW 52201, N'Motivul excepției de preț se scrie pe documentul în ciornă.', 1;
    IF @ReasonId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.ReasonCode WHERE Id = @ReasonId AND Kind = 6 AND IsActive = 1)
        THROW 52013, N'Motivul excepției de preț nu există sau nu e de tipul „excepție de preț”.', 1;

    IF @DocumentType = 3
    BEGIN
        UPDATE sales.SalesProforma SET PriceReasonId = @ReasonId, PriceNote = NULLIF(LTRIM(RTRIM(@Note)), N''), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
        SELECT Id, RowVersion FROM sales.SalesProforma WHERE Id = @Id;
    END
    ELSE
    BEGIN
        UPDATE sales.SalesInvoice SET PriceReasonId = @ReasonId, PriceNote = NULLIF(LTRIM(RTRIM(@Note)), N''), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
        SELECT Id, RowVersion FROM sales.SalesInvoice WHERE Id = @Id;
    END;
END;
