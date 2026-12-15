CREATE OR ALTER PROCEDURE fin.usp_OpeningBalance_Compare
    @CompanyId int
AS
BEGIN
    -- Comparatia din raportul importului de partide initiale (F3 4.9 pasul 3; RAMAS 2.8): pe rol, soldul (D − C) al conturilor de clienti
    -- (CustomerReceivable, CustomerAdvance) si de furnizori (SupplierPayable, SupplierAdvance) din balanta de pornire (ultimul import C3 3.7 neanulat,
    -- soldul final la ziua dinaintea startului) si partidele initiale deja importate, in lei. Aceleasi conturi ca la concordanta validarii (51915).
    -- Fara balanta de pornire, StartDate si BalanceRon sunt NULL.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ImportId int, @Start date;
    SELECT TOP (1) @ImportId = Id, @Start = StartDate FROM fin.OpeningBalanceImport WHERE CompanyId = @CompanyId AND Status IN (1, 2) ORDER BY Id DESC;
    DECLARE @Before date = DATEADD(DAY, -1, @Start);

    DECLARE @RoleCodes TABLE (Area tinyint, Code nvarchar(20));
    IF @ImportId IS NOT NULL
        INSERT INTO @RoleCodes
        SELECT DISTINCT CASE WHEN r.Role IN ('CustomerReceivable', 'CustomerAdvance') THEN 1 ELSE 2 END, a.Code
        FROM fin.GlAccountRoleAssignment AS r JOIN fin.GlAccount AS a ON a.Id = r.AccountId
        WHERE r.Role IN ('CustomerReceivable', 'CustomerAdvance', 'SupplierPayable', 'SupplierAdvance') AND (r.CompanyId IS NULL OR r.CompanyId = @CompanyId)
          AND r.ValidFrom <= @Before AND (r.ValidTo IS NULL OR r.ValidTo >= @Before);

    DECLARE @Balance TABLE (Area tinyint PRIMARY KEY, Amount decimal(19,2));
    INSERT INTO @Balance
    SELECT rc.Area, SUM(x.ClosingDebit - x.ClosingCredit)
    FROM fin.OpeningBalanceImportRow AS x
    JOIN fin.GlAccount AS a ON a.Id = x.AccountId
    CROSS APPLY (SELECT TOP (1) c.Area FROM @RoleCodes AS c
                 WHERE a.Code = c.Code OR a.Code LIKE c.Code + N'.%' OR (CHARINDEX(N'.', c.Code) = 0 AND a.Code LIKE c.Code + N'[0-9]%')) AS rc
    WHERE x.ImportId = @ImportId
    GROUP BY rc.Area;

    SELECT r.Role, @Start AS StartDate,
        CASE WHEN @ImportId IS NULL THEN NULL ELSE ISNULL(b.Amount, 0) END AS BalanceRon,
        ISNULL((SELECT SUM(o.AmountRon) FROM fin.OpenItem AS o
                WHERE o.CompanyId = @CompanyId AND o.Role = r.Role AND o.SourceDocumentType = 'Finance.OpeningBalance'), 0) AS ExistingRon
    FROM (VALUES (CAST(1 AS tinyint)), (CAST(2 AS tinyint))) AS r (Role)
    LEFT JOIN @Balance AS b ON b.Area = r.Role
    ORDER BY r.Role;
END;
