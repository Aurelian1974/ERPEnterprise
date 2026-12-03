CREATE OR ALTER PROCEDURE purch.usp_Rfq_InviteSupplier
    @CompanyId    int,
    @Id           bigint,
    @PartnerId    int,
    @ContactEmail nvarchar(200) = NULL,
    @Language     char(2)
AS
BEGIN
    -- Un furnizor adaugat la o cerere in ciorna sau trimisa (02.04 A2 3.4); pleaca la urmatoarea trimitere. Furnizorul blocat: 53010.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    DECLARE @Status tinyint = (SELECT [Status] FROM purch.Rfq WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'Cererea de ofertă nu există.', 1;
    IF @Status NOT IN (1, 3)
        THROW 53102, N'La cererea atribuită, închisă sau anulată nu se mai adaugă furnizori.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1 AND IsSupplier = 1)
        THROW 53002, N'Partenerul nu există, e inactiv sau nu are rolul de furnizor.', 1;
    IF EXISTS (SELECT 1 FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND IsBlocked = 1)
        THROW 53010, N'Furnizorul este blocat.', 1;
    IF NOT EXISTS (SELECT 1 FROM purch.RfqSupplier WHERE RfqId = @Id AND PartnerId = @PartnerId)
        INSERT INTO purch.RfqSupplier (RfqId, PartnerId, ContactEmail, [Language]) VALUES (@Id, @PartnerId, NULLIF(LTRIM(RTRIM(@ContactEmail)), N''), @Language);
    COMMIT;
END;
GO
