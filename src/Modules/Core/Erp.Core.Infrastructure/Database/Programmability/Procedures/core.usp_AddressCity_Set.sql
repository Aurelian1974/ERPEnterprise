CREATE OR ALTER PROCEDURE core.usp_AddressCity_Set
    @Kind           tinyint,
    @Id             int,
    @CitySirutaCode int,
    @PartnerId      int = NULL,
    @CompanyId      int,
    @UserId         int
AS
BEGIN
    -- Alegerea localitatii SIRUTA pentru o adresa din lista „Adrese fără localitate SIRUTA” (PLAN-NUCLEU N1.8). Localitatea e activa si
    -- din judetul adresei (50022); textul devine numele oficial. Organizarea (Kind 1-4) e doar a firmei curente; accesul pe partener
    -- (Kind 5-6) il verifica handler-ul (IOwnerAccess) pe @PartnerId, iar adresa trebuie sa fie a lui. La sediul firmei, versiunile cu acelasi judet si aceeasi localitate text primesc
    -- acelasi cod (core.usp_CompanyVersion_Apply copiaza versiunea in core.Company).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @County nvarchar(3), @Country char(2), @OldCity nvarchar(100), @Owner int;
    IF @Kind = 1 SELECT @County = CountyCode, @Country = CountryCode, @OldCity = City, @Owner = Id FROM core.Company WHERE Id = @Id;
    ELSE IF @Kind = 2 SELECT @County = CountyCode, @Country = CountryCode, @OldCity = City, @Owner = CompanyId FROM core.CompanyAddress WHERE Id = @Id;
    ELSE IF @Kind = 3 SELECT @County = CountyCode, @Country = CountryCode, @OldCity = City, @Owner = CompanyId FROM core.Branch WHERE Id = @Id;
    ELSE IF @Kind = 4 SELECT @County = CountyCode, @Country = CountryCode, @OldCity = City, @Owner = CompanyId FROM core.Location WHERE Id = @Id;
    ELSE IF @Kind = 5 SELECT @County = CountyCode, @Country = CountryCode, @OldCity = City, @Owner = @CompanyId FROM core.Partner WHERE Id = @Id AND Id = @PartnerId;
    ELSE IF @Kind = 6 SELECT @County = CountyCode, @Country = CountryCode, @OldCity = City, @Owner = @CompanyId FROM core.PartnerAddress WHERE Id = @Id AND PartnerId = @PartnerId;
    ELSE THROW 50021, N'Tipul adresei nu e cunoscut.', 1;

    IF @Owner IS NULL OR @Owner <> @CompanyId
        THROW 50027, N'Adresa nu există sau nu e a firmei curente.', 1;

    DECLARE @Name nvarchar(100) = (SELECT c.Name FROM core.City AS c
                                   WHERE c.SirutaCode = @CitySirutaCode AND c.[Level] = 3 AND c.IsActive = 1 AND c.CountyCode = @County AND @Country = 'RO');
    IF @Name IS NULL
        THROW 50022, N'Localitatea aleasă nu există în nomenclatorul SIRUTA sau nu aparține județului adresei.', 1;

    IF @Kind = 1
    BEGIN
        UPDATE core.CompanyVersion SET City = @Name, CitySirutaCode = @CitySirutaCode, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE CompanyId = @Id AND CountryCode = 'RO' AND CitySirutaCode IS NULL AND CountyCode = @County AND City = @OldCity;
        UPDATE core.Company SET City = @Name, CitySirutaCode = @CitySirutaCode, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    END
    ELSE IF @Kind = 2 UPDATE core.CompanyAddress SET City = @Name, CitySirutaCode = @CitySirutaCode, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    ELSE IF @Kind = 3 UPDATE core.Branch SET City = @Name, CitySirutaCode = @CitySirutaCode, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    ELSE IF @Kind = 4 UPDATE core.Location SET City = @Name, CitySirutaCode = @CitySirutaCode, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    ELSE IF @Kind = 5 UPDATE core.Partner SET City = @Name, CitySirutaCode = @CitySirutaCode, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    ELSE UPDATE core.PartnerAddress SET City = @Name, CitySirutaCode = @CitySirutaCode, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
END;
