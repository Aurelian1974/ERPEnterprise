CREATE OR ALTER PROCEDURE fin.usp_FinancialStatement_ConfirmCategory
    @CompanyId   int,
    @Year        smallint,
    @Kind        tinyint,
    @Category    tinyint,
    @RowVersion  binary(8),
    @UserId      int
AS
BEGIN
    -- Confirmarea categoriei entitatii (C5 3.6, C5.2b): propunerea sau alta categorie aleasa de utilizator; situatiile revin in Ciorna (formularele se
    -- recalculeaza pe categoria confirmata). Intoarce RowVersion-ul nou.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @Id int, @Status tinyint, @Version binary(8);
    SELECT @Id = Id, @Status = Status, @Version = RowVersion
    FROM fin.FinancialStatement WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND Year = @Year AND Kind = @Kind;
    IF @Id IS NULL
        THROW 51971, N'Situațiile financiare nu sunt calculate.', 1;
    IF @Version <> @RowVersion
        THROW 51972, N'Situațiile au fost modificate între timp.', 1;
    IF @Status = 4
        THROW 51978, N'Situațiile financiare au fost depuse; nu se mai modifică.', 1;
    UPDATE fin.FinancialStatement SET EntityCategory = @Category, CategoryConfirmed = 1, CategoryConfirmedAt = SYSUTCDATETIME(), CategoryConfirmedBy = @UserId,
        Status = 1, GeneratedAt = NULL, FileContent = NULL, FileName = NULL
    WHERE Id = @Id;
    COMMIT;
    SELECT RowVersion FROM fin.FinancialStatement WHERE Id = @Id;
END;
