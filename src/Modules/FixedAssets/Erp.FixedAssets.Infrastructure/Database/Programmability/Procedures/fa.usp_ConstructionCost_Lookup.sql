CREATE OR ALTER PROCEDURE fa.usp_ConstructionCost_Lookup
    @CompanyId           int,
    @Mode                tinyint,
    @CostId              bigint = NULL,
    @SourceDocumentType  varchar(40) = NULL,
    @SourceLineId        bigint = NULL
AS
BEGIN
    -- Citiri ale costurilor investitiei in curs (02.15 M2.5a). @Mode 1: investitia costului @CostId din firma data (gol daca nu exista); @Mode 2: suma costurilor active
    -- luate din linia sursa data, pe toate investitiile firmei (ultima parte a liniei facturii ia restul exact).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT c.ConstructionId
        FROM fa.ConstructionCost AS c
        JOIN fa.ConstructionInProgress AS p ON p.Id = c.ConstructionId
        WHERE c.Id = @CostId AND p.CompanyId = @CompanyId;
    ELSE IF @Mode = 2
        SELECT ISNULL(SUM(c.Amount), 0)
        FROM fa.ConstructionCost AS c
        JOIN fa.ConstructionInProgress AS p ON p.Id = c.ConstructionId
        WHERE p.CompanyId = @CompanyId AND c.Status = 2 AND c.SourceDocumentType = @SourceDocumentType AND c.SourceLineId = @SourceLineId;
END;
