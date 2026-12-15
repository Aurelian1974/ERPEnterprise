CREATE OR ALTER PROCEDURE fa.usp_AssetOpening_Resolve
    @CompanyId  int,
    @Keys       nvarchar(max)
AS
BEGIN
    -- Codurile unui fisier de preluare initiala (02.15 M2 3.8), ca JSON [{"k": tipul, "v": cheia}]: LOC locatia (codul), EMP angajatul (marca, exact),
    -- CC centrul de cost (codul valorii COST_CENTER), SUP furnizorul (codul sau codul fiscal; codul are prioritate) si INV numerele de inventar care
    -- exista deja in firma (pe tot istoricul, 65104); CUS gestiunea de mijloace fixe (codul, M4.1c); OBI articolul obiect de inventar (codul, M6.4). Intoarce cheile gasite: tipul, cheia, Id-ul si
    -- Ambiguous (mai multi furnizori cu acelasi cod fiscal).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @K TABLE (Kind varchar(3) NOT NULL, [Key] nvarchar(100) COLLATE DATABASE_DEFAULT NOT NULL, KeyUpper AS UPPER([Key]), PRIMARY KEY (Kind, [Key]));
    INSERT INTO @K (Kind, [Key])
    SELECT DISTINCT j.k, LTRIM(RTRIM(j.v))
    FROM OPENJSON(@Keys) WITH (k varchar(3) '$.k', v nvarchar(100) '$.v') AS j
    WHERE j.k IS NOT NULL AND LTRIM(RTRIM(ISNULL(j.v, N''))) <> N'';

    SELECT k.Kind, k.[Key], CAST(l.Id AS bigint) AS Id, CAST(0 AS bit) AS Ambiguous
    FROM @K AS k
    JOIN core.Location AS l ON l.CompanyId = @CompanyId AND l.IsActive = 1 AND l.CodeKey = k.KeyUpper
    WHERE k.Kind = 'LOC'
    UNION ALL
    SELECT k.Kind, k.[Key], MIN(e.Id), CAST(CASE WHEN COUNT(*) > 1 THEN 1 ELSE 0 END AS bit)
    FROM @K AS k
    JOIN core.Employee AS e ON e.CompanyId = @CompanyId AND e.IsActive = 1 AND e.EmployeeNo = k.[Key]
    WHERE k.Kind = 'EMP'
    GROUP BY k.Kind, k.[Key]
    UNION ALL
    SELECT k.Kind, k.[Key], CAST(d.Id AS bigint), CAST(0 AS bit)
    FROM @K AS k
    JOIN core.DimensionValue AS d ON d.CompanyId = @CompanyId AND d.DimensionType = 'COST_CENTER' AND d.IsActive = 1 AND d.CodeKey = k.KeyUpper
    WHERE k.Kind = 'CC'
    UNION ALL
    SELECT k.Kind, k.[Key], MIN(m.PartnerId), CAST(CASE WHEN COUNT(DISTINCT m.PartnerId) > 1 THEN 1 ELSE 0 END AS bit)
    FROM @K AS k
    CROSS APPLY (
        SELECT CAST(p.Id AS bigint) AS PartnerId FROM core.Partner AS p WHERE p.IsActive = 1 AND p.CodeKey = k.KeyUpper
        UNION ALL
        SELECT p.Id FROM core.Partner AS p WHERE p.IsActive = 1 AND p.FiscalCode = k.[Key]
          AND NOT EXISTS (SELECT 1 FROM core.Partner AS c WHERE c.IsActive = 1 AND c.CodeKey = k.KeyUpper)) AS m
    WHERE k.Kind = 'SUP'
    GROUP BY k.Kind, k.[Key]
    UNION ALL
    SELECT k.Kind, k.[Key], a.Id, CAST(0 AS bit)
    FROM @K AS k
    JOIN fa.Asset AS a ON a.CompanyId = @CompanyId AND a.InventoryNumberKey = k.KeyUpper
    WHERE k.Kind = 'INV'
    UNION ALL
    SELECT k.Kind, k.[Key], CAST(c.Id AS bigint), CAST(0 AS bit)
    FROM @K AS k
    JOIN fa.AssetCustody AS c ON c.CompanyId = @CompanyId AND c.IsActive = 1 AND c.CodeKey = k.KeyUpper
    WHERE k.Kind = 'CUS'
    UNION ALL
    SELECT k.Kind, k.[Key], CAST(i.Id AS bigint), CAST(0 AS bit)
    FROM @K AS k
    JOIN core.Item AS i ON i.IsActive = 1 AND i.ItemType = 9 AND i.CodeKey = k.KeyUpper
    WHERE k.Kind = 'OBI';
END;
