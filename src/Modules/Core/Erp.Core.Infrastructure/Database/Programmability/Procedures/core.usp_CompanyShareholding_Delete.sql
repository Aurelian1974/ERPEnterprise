CREATE OR ALTER PROCEDURE core.usp_CompanyShareholding_Delete
    @Id            int,
    @HeldCompanyId int,
    @RowVersion    binary(8),
    @UserId        int
AS
BEGIN
    -- Stergerea unei participatii (02.01, 3.1.1): nu e document, nu are istoric pe intervale (in afara perimetrului); auditul o pastreaza.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE FROM core.CompanyShareholding
    WHERE Id = @Id AND HeldCompanyId = @HeldCompanyId AND RowVersion = @RowVersion;

    IF @@ROWCOUNT = 0
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM core.CompanyShareholding WHERE Id = @Id AND HeldCompanyId = @HeldCompanyId)
            THROW 50027, N'Participația nu există la această firmă.', 1;
        THROW 50006, N'Participația a fost modificată de alt utilizator; reîncărcați datele.', 1;
    END;

    SELECT @Id AS Id, CAST(0x0000000000000000 AS binary(8)) AS RowVersion;
END;
