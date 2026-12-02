CREATE OR ALTER PROCEDURE purch.usp_BuyerAssignment_Delete
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- Sterge o alocare a achizitorului (02.04, A1 3.8); nu e referita de documente. Lipsa randului: 53013.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE FROM purch.BuyerAssignment WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @@ROWCOUNT = 0
        THROW 53013, N'Alocarea achizitorului nu există.', 1;
END;
