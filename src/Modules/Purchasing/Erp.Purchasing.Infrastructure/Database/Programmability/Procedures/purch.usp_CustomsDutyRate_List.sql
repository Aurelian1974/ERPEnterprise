CREATE OR ALTER PROCEDURE purch.usp_CustomsDutyRate_List
    @CnCode varchar(10) = NULL
AS
BEGIN
    -- Ratele vamale (02.04 A6 3.1.1), pe cod sau toate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (1000) Id, CnCode, CountryCode, CountryGroupId, PreferenceCode, MeasureType, RatePct, ProofOfOriginType, ValidFrom, ValidTo, Source
    FROM purch.CustomsDutyRate
    WHERE @CnCode IS NULL OR CnCode = @CnCode OR CnCode LIKE @CnCode + '%'
    ORDER BY CnCode, MeasureType, ValidFrom DESC;
END;
