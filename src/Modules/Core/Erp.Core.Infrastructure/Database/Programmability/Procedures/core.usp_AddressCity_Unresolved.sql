CREATE OR ALTER PROCEDURE core.usp_AddressCity_Unresolved
    @Area      tinyint,
    @UserId    int,
    @CompanyId int,
    @Top       int = 500
AS
BEGIN
    -- Lista „Adrese fără localitate SIRUTA” (02.01, 3.5; decizia D5; PLAN-NUCLEU N1.8): adresele din Romania fara cod SIRUTA.
    -- @Area 1: organizarea firmei curente (sediul, adresele firmei, punctele de lucru, locatiile); @Area 2: partenerii pe care
    -- utilizatorul ii poate modifica pe firma curenta (sediul si adresele lor). Kind: 1 sediul firmei, 2 adresa firmei, 3 punct de lucru,
    -- 4 locatie, 5 sediul partenerului, 6 adresa partenerului. Proposals: cel mult trei localitati din judet cu inceputul numelui la fel.
    SET NOCOUNT ON;

    DECLARE @Rows TABLE (
        Kind       tinyint        NOT NULL,
        Id         int            NOT NULL,
        OwnerId    int            NOT NULL,
        OwnerCode  nvarchar(50)   NULL,
        OwnerName  nvarchar(250)  NOT NULL,
        Label      nvarchar(200)  NULL,
        Address    nvarchar(300)  NULL,
        CountyCode nvarchar(3)    NULL,
        City       nvarchar(100)  NULL
    );

    IF @Area = 1
    BEGIN
        INSERT INTO @Rows
        SELECT 1, c.Id, c.Id, c.Code, c.Name, NULL, c.Address, c.CountyCode, c.City
        FROM core.Company AS c WHERE c.Id = @CompanyId AND c.CountryCode = 'RO' AND c.CitySirutaCode IS NULL;
        INSERT INTO @Rows
        SELECT 2, a.Id, c.Id, c.Code, c.Name, t.Name, a.Address, a.CountyCode, a.City
        FROM core.CompanyAddress AS a JOIN core.Company AS c ON c.Id = a.CompanyId JOIN core.AddressType AS t ON t.Id = a.AddressType
        WHERE a.CompanyId = @CompanyId AND a.CountryCode = 'RO' AND a.CitySirutaCode IS NULL;
        INSERT INTO @Rows
        SELECT 3, b.Id, b.CompanyId, b.Code, b.Name, NULL, b.Address, b.CountyCode, b.City
        FROM core.Branch AS b WHERE b.CompanyId = @CompanyId AND b.CountryCode = 'RO' AND b.CitySirutaCode IS NULL;
        INSERT INTO @Rows
        SELECT 4, l.Id, l.CompanyId, l.Code, l.Name, NULL, l.Address, l.CountyCode, l.City
        FROM core.Location AS l WHERE l.CompanyId = @CompanyId AND l.CountryCode = 'RO' AND l.CitySirutaCode IS NULL;
    END
    ELSE IF @Area = 2
    BEGIN
        INSERT INTO @Rows
        SELECT TOP (@Top) 5, p.Id, p.Id, p.Code, p.Name, NULL, p.Address, p.CountyCode, p.City
        FROM core.Partner AS p
        WHERE p.CountryCode = 'RO' AND p.CitySirutaCode IS NULL AND p.MergedIntoId IS NULL
          AND EXISTS (SELECT 1 FROM core.fn_UserOwnerAccess(@UserId, @CompanyId, N'Core.Partner.Manage', 1, p.OwnerCompanyId, p.OwnerBranchId, p.OwnerLocationId))
        ORDER BY p.Name;
        INSERT INTO @Rows
        SELECT TOP (@Top) 6, a.Id, p.Id, p.Code, p.Name, t.Name, a.Address, a.CountyCode, a.City
        FROM core.PartnerAddress AS a JOIN core.Partner AS p ON p.Id = a.PartnerId JOIN core.AddressType AS t ON t.Id = a.AddressType
        WHERE a.CountryCode = 'RO' AND a.CitySirutaCode IS NULL AND p.MergedIntoId IS NULL
          AND EXISTS (SELECT 1 FROM core.fn_UserOwnerAccess(@UserId, @CompanyId, N'Core.Partner.Manage', 1, p.OwnerCompanyId, p.OwnerBranchId, p.OwnerLocationId))
        ORDER BY p.Name;
    END
    ELSE
        THROW 50021, N'Zona listei este 1 (organizarea) sau 2 (partenerii).', 1;

    SELECT TOP (@Top) r.Kind, r.Id, r.OwnerId, r.OwnerCode, r.OwnerName, r.Label, r.Address, r.CountyCode, r.City,
           (SELECT TOP (3) c.SirutaCode, c.Name
            FROM core.City AS c
            WHERE c.CountyCode = r.CountyCode AND c.[Level] = 3 AND c.IsActive = 1 AND LEN(LTRIM(r.City)) >= 2
              AND c.NameSearch LIKE (LEFT(LTRIM(r.City), 3) + N'%') COLLATE Latin1_General_100_CI_AI_SC_UTF8
            ORDER BY ABS(LEN(c.Name) - LEN(r.City)), c.Name
            FOR JSON PATH) AS Proposals
    FROM @Rows AS r
    ORDER BY r.OwnerName, r.Kind, r.Id;
END;
