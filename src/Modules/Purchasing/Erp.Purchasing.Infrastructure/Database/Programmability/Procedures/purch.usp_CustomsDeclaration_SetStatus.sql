CREATE OR ALTER PROCEDURE purch.usp_CustomsDeclaration_SetStatus
    @Id         bigint,
    @Status     tinyint,
    @Number     nvarchar(30) = NULL,
    @UserId     int,
    @RowVersion binary(8)
AS
BEGIN
    -- SP-25, exceptie: apelata dupa citirea DVI-ului pe firma curenta (validare, stornare).
    -- Validarea (numarul din seria DVI) sau stornarea DVI-ului (02.04 A6 3.1); versiune diferita: 53014.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE purch.ImportCustomsDeclaration
    SET [Status] = @Status, Number = ISNULL(@Number, Number),
        ValidatedAt = CASE WHEN @Status = 3 THEN SYSUTCDATETIME() ELSE ValidatedAt END, ValidatedBy = CASE WHEN @Status = 3 THEN @UserId ELSE ValidatedBy END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id AND RowVersion = @RowVersion;
    IF @@ROWCOUNT = 0
        THROW 53014, N'DVI-ul a fost modificat de alt utilizator; reîncărcați datele.', 1;

    SELECT RowVersion FROM purch.ImportCustomsDeclaration WHERE Id = @Id;
END;
