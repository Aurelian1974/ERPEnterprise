CREATE OR ALTER PROCEDURE fa.usp_Construction_OpenProjects
    @CompanyId  int,
    @ProjectIds nvarchar(max)
AS
BEGIN
    -- Proiectele date (JSON) ale unei investitii in curs deschise a firmei (active sau decontate partial; 02.15 M2 3.5, pasul M2.5b): Stocurile conteaza pe
    -- 231.INV liniile bonului de consum de pe aceste proiecte.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT DISTINCT c.ProjectId
    FROM fa.ConstructionInProgress AS c
    WHERE c.CompanyId = @CompanyId AND c.Status IN (1, 2)
      AND c.ProjectId IN (SELECT TRY_CAST([value] AS int) FROM OPENJSON(@ProjectIds));
END;
