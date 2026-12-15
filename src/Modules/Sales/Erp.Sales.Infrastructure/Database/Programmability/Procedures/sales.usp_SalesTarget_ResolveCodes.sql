CREATE OR ALTER PROCEDURE sales.usp_SalesTarget_ResolveCodes
    @CompanyId int,
    @Codes     sales.TargetCodeList READONLY
AS
BEGIN
    -- Codurile din fisierul de tinte (02.03, V7 3.3), fara diferenta de majuscule: 1 agent si 3 echipa (agentul activ al firmei), 2 zona activa a firmei,
    -- 4 grupa de articole activa, 5 canal activ, 6 client activ (codul partenerului sau codul fiscal). DimensionId gol = codul nu exista.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.RowNo,
           CASE c.Dimension
               WHEN 1 THEN (SELECT a.Id FROM sales.SalesAgent AS a WHERE a.CompanyId = @CompanyId AND a.CodeKey = UPPER(c.Code) AND a.IsActive = 1)
               WHEN 3 THEN (SELECT a.Id FROM sales.SalesAgent AS a WHERE a.CompanyId = @CompanyId AND a.CodeKey = UPPER(c.Code) AND a.IsActive = 1)
               WHEN 2 THEN (SELECT z.Id FROM sales.SalesZone AS z WHERE z.CompanyId = @CompanyId AND z.CodeKey = UPPER(c.Code) AND z.IsActive = 1)
               WHEN 4 THEN (SELECT TOP (1) g.Id FROM core.ItemGroup AS g WHERE g.CodeKey = UPPER(c.Code) AND g.IsActive = 1 ORDER BY g.Id)
               WHEN 5 THEN (SELECT TOP (1) ch.Id FROM sales.SalesChannel AS ch WHERE ch.CodeKey = UPPER(c.Code) AND ch.IsActive = 1 ORDER BY ch.Id)
               WHEN 6 THEN ISNULL((SELECT TOP (1) p.Id FROM core.Partner AS p WHERE p.CodeKey = UPPER(c.Code) AND p.IsActive = 1 ORDER BY p.Id),
                                  (SELECT TOP (1) p.Id FROM core.Partner AS p WHERE p.FiscalCode = c.Code AND p.IsActive = 1 ORDER BY p.Id))
           END AS DimensionId
    FROM @Codes AS c
    ORDER BY c.RowNo;
END;
