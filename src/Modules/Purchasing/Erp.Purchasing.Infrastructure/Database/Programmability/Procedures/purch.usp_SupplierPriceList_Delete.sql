CREATE OR ALTER PROCEDURE purch.usp_SupplierPriceList_Delete
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- Sterge o ciorna cu liniile ei (SQL-15: cascada doar pe ciorna). Lista lipseste: 53017; lista nu e ciorna: 53016.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT Status FROM purch.SupplierPriceList WITH (UPDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'Lista de prețuri nu există.', 1;
    IF @Status <> 1
        THROW 53016, N'Doar o listă în stare de ciornă se poate șterge.', 1;

    DELETE FROM purch.SupplierPriceList WHERE Id = @Id;
END;
