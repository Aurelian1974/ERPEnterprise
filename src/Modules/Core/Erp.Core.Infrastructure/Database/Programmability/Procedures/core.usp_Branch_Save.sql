CREATE OR ALTER PROCEDURE core.usp_Branch_Save
    @Id          int = NULL,
    @CompanyId   int,
    @Code        nvarchar(20),
    @Name        nvarchar(200),
    @Address     nvarchar(300),
    @City        nvarchar(100),
    @CountyCode  nvarchar(3) = NULL,
    @CountryCode char(2),
    @PostalCode  nvarchar(10) = NULL,
    @Phone       nvarchar(30) = NULL,
    @Email       nvarchar(254) = NULL,
    @CitySirutaCode int = NULL,
    @BranchKind       tinyint = 2,          -- 1 sucursala, 2 punct de lucru
    @ParentBranchId   int = NULL,           -- sucursala-parinte a punctului de lucru (aceeasi firma)
    @FiscalCode       nvarchar(10) = NULL,
    @TradeRegisterNo  nvarchar(30) = NULL,
    @EmployeeCount    int = 0,
    @IsDesignatedSeat bit = 0,
    @IsActive    bit,
    @RowVersion  binary(8) = NULL,
    @UserId      int
AS
BEGIN
    -- Sucursala sau punct de lucru (02.01, 3.1 si 3.1.1): codul unic in firma; nu se muta in alta firma; cu locatii sau puncte de
    -- lucru active nu se dezactiveaza. Punctul de lucru sta direct sub firma sau sub o sucursala activa a aceleiasi firme; sucursala
    -- are CUI si numar ORC proprii. CUI-ul unui sediu nu poate fi al altui sediu sau al unei firme. Sediul desemnat e unic pe firma si UAT.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Company WHERE Id = @CompanyId AND IsActive = 1)
        THROW 50021, N'Firma nu există sau este inactivă.', 1;

    IF NOT EXISTS (SELECT 1 FROM core.Country WHERE Code = @CountryCode AND IsActive = 1)
       OR (@CountryCode = 'RO' AND @CountyCode IS NULL)
       OR (@CountyCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.County WHERE Code = @CountyCode AND CountryCode = @CountryCode AND IsActive = 1))
        THROW 50022, N'Țara sau județul nu există în nomenclator.', 1;

    IF EXISTS (SELECT 1 FROM core.Branch WITH (UPDLOCK, HOLDLOCK)
               WHERE CompanyId = @CompanyId AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 50018, N'Codul punctului de lucru există deja în firmă.', 1;

    IF @BranchKind = 1 AND (@ParentBranchId IS NOT NULL OR @IsDesignatedSeat = 1)
       OR (@ParentBranchId IS NOT NULL AND (@ParentBranchId = @Id OR NOT EXISTS (
               SELECT 1 FROM core.Branch WHERE Id = @ParentBranchId AND CompanyId = @CompanyId AND BranchKind = 1 AND IsActive = 1)))
        THROW 50052, N'Punctul de lucru poate aparține doar unei sucursale active a aceleiași firme; sucursala aparține direct firmei.', 1;

    IF @FiscalCode IS NOT NULL
       AND (EXISTS (SELECT 1 FROM core.Branch WITH (UPDLOCK, HOLDLOCK) WHERE FiscalCode = @FiscalCode AND (@Id IS NULL OR Id <> @Id))
            OR EXISTS (SELECT 1 FROM core.Company WHERE FiscalCode = @FiscalCode))
        THROW 50053, N'CUI-ul este deja folosit de alt sediu sau de o firmă.', 1;

    IF @Id IS NOT NULL AND @BranchKind = 2
       AND EXISTS (SELECT 1 FROM core.Branch WHERE ParentBranchId = @Id)
        THROW 50054, N'Sucursala are puncte de lucru; mutați-le întâi, apoi schimbați tipul.', 1;

    -- Localitatea SIRUTA (02.01, 3.5): codul ales se verifica, fara cod se cauta dupa nume (usp_City_Resolve).
    EXEC core.usp_City_Resolve @CountryCode, @CountyCode, @City OUTPUT, @CitySirutaCode OUTPUT;

    -- Un singur sediu desemnat pe firma si UAT (formularul 060); UAT-ul vine din localitatea SIRUTA.
    IF @IsDesignatedSeat = 1 AND @IsActive = 1
    BEGIN
        DECLARE @Uat int = (SELECT UatSirutaCode FROM core.fn_CityUat(@CitySirutaCode));
        IF @Uat IS NULL
            THROW 50022, N'Sediul desemnat are nevoie de localitatea din nomenclatorul SIRUTA (în București, cu sectorul).', 1;
        IF EXISTS (SELECT 1 FROM core.Branch AS b WITH (UPDLOCK, HOLDLOCK)
                   CROSS APPLY core.fn_CityUat(b.CitySirutaCode) AS u
                   WHERE b.CompanyId = @CompanyId AND b.IsDesignatedSeat = 1 AND b.IsActive = 1 AND u.UatSirutaCode = @Uat
                     AND (@Id IS NULL OR b.Id <> @Id))
            THROW 50055, N'Firma are deja un sediu desemnat în această unitate administrativ-teritorială.', 1;
    END;

    IF @Id IS NULL
    BEGIN
        INSERT INTO core.Branch (CompanyId, Code, Name, Address, City, CitySirutaCode, CountyCode, CountryCode, PostalCode, Phone, Email,
                                 BranchKind, ParentBranchId, FiscalCode, TradeRegisterNo, EmployeeCount, IsDesignatedSeat, IsActive, CreatedBy)
        VALUES (@CompanyId, @Code, @Name, @Address, @City, @CitySirutaCode, @CountyCode, @CountryCode, @PostalCode, @Phone, @Email,
                @BranchKind, @ParentBranchId, @FiscalCode, @TradeRegisterNo, @EmployeeCount, @IsDesignatedSeat, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        IF @IsActive = 0 AND EXISTS (SELECT 1 FROM core.Location WHERE BranchId = @Id AND IsActive = 1)
            THROW 50020, N'Punctul de lucru are locații active; dezactivați-le întâi.', 1;
        IF @IsActive = 0 AND EXISTS (SELECT 1 FROM core.Branch WHERE ParentBranchId = @Id AND IsActive = 1)
            THROW 50020, N'Sucursala are puncte de lucru active; dezactivați-le întâi.', 1;

        UPDATE core.Branch
        SET Code = @Code, Name = @Name, Address = @Address, City = @City, CitySirutaCode = @CitySirutaCode, CountyCode = @CountyCode, CountryCode = @CountryCode,
            PostalCode = @PostalCode, Phone = @Phone, Email = @Email, BranchKind = @BranchKind, ParentBranchId = @ParentBranchId,
            FiscalCode = @FiscalCode, TradeRegisterNo = @TradeRegisterNo, EmployeeCount = @EmployeeCount, IsDesignatedSeat = @IsDesignatedSeat,
            IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND CompanyId = @CompanyId AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM core.Branch WHERE Id = @Id AND CompanyId = @CompanyId)
                THROW 50027, N'Punctul de lucru nu există în această firmă.', 1;
            THROW 50006, N'Punctul de lucru a fost modificat de alt utilizator; reîncărcați datele.', 1;
        END;
    END;

    SELECT Id, RowVersion FROM core.Branch WHERE Id = @Id;
END;
