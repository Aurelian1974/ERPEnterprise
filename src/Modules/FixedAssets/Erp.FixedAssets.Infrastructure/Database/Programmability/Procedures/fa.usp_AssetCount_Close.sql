CREATE OR ALTER PROCEDURE fa.usp_AssetCount_Close
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8)
AS
BEGIN
    -- Inchiderea inventarului validat (02.15 M7 2 regula 5; pasul M7.3): toate documentele generate trebuie validate (65861, cu numarul celor
    -- ramase in ciorna sau renuntate), apoi starea 4. 65850 inventarul nu e validat, 65016 versiunea. Intoarce versiunea si an-ul datei.
    -- Cifrele (SP-29): inventarul (Status) 3 validat, 4 inchis.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.AssetCount WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Inventarul nu există în firma curentă.', 1;
    IF @Status <> 3
        THROW 65850, N'Se închide numai inventarul validat.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Inventarul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;

    DECLARE @Pending int = (
        SELECT COUNT(DISTINCT CONCAT(r.DocumentType, N':', r.DocumentId))
        FROM fa.AssetCountResolution AS r
        OUTER APPLY fa.tvf_AssetCountDocument(r.DocumentType, r.DocumentId) AS doc
        WHERE r.AssetCountId = @Id AND r.DocumentId IS NOT NULL AND ISNULL(doc.IsValidated, 0) = 0);
    IF @Pending > 0
    BEGIN
        DECLARE @Message nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Inventarul are ', @Pending, N' documente generate nevalidate; validați-le înainte de închidere.'));
        THROW 65861, @Message, 1;
    END;

    UPDATE fa.AssetCount SET Status = 4, ClosedAt = SYSUTCDATETIME(), ClosedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    SELECT RowVersion FROM fa.AssetCount WHERE Id = @Id;
END;
