CREATE OR ALTER PROCEDURE purch.usp_SupplierUomMap_Delete
    @Id int
AS
BEGIN
    -- Sterge o mapare a UM-ului furnizorului (02.04, A1 3.5). Lipsa randului: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE FROM purch.SupplierUomMap WHERE Id = @Id;

    IF @@ROWCOUNT = 0
        THROW 53017, N'Maparea nu există.', 1;
END;
