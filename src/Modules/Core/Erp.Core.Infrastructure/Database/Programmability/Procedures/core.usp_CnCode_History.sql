CREATE OR ALTER PROCEDURE core.usp_CnCode_History
    @Key varchar(16)
AS
BEGIN
    -- Perioadele unei chei din nomenclatura combinata (ecranul NC8; PLAN-NUCLEU N1.5), cea mai noua prima.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Code, NameRo, NameEn, SupplementaryUom, ValidFrom, ValidTo, SourceVersion
    FROM core.CnCodeHistory
    WHERE [Key] = @Key
    ORDER BY ValidFrom DESC;
END;
