CREATE OR ALTER PROCEDURE core.usp_CnCode_AtDate
    @Code varchar(8),
    @Date date
AS
BEGIN
    -- Procedura publica (NUCLEU 7; PLAN-NUCLEU N1.5): denumirea si UM suplimentara a unui cod NC8 la o data, din istoric (Intrastat S7.7
    -- declara luna de referinta cu nomenclatorul ei). Niciun rand = codul nu era in vigoare la data data.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (1) Code, NameRo, NameEn, SupplementaryUom, ValidFrom, ValidTo
    FROM core.CnCodeHistory
    WHERE Code = @Code AND Kind = 5 AND ValidFrom <= @Date AND (ValidTo IS NULL OR ValidTo >= @Date)
    ORDER BY ValidFrom DESC;
END;
