CREATE OR ALTER PROCEDURE purch.usp_SupplierItemMatchRule_Delete
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- Sterge o regula de potrivire (02.04, A1 3.5); nu e referita de documente. Lipsa randului: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE FROM purch.SupplierItemMatchRule WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @@ROWCOUNT = 0
        THROW 53017, N'Regula nu există.', 1;
END;
