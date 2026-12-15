CREATE OR ALTER PROCEDURE fa.usp_DepreciationProfile_List
AS
BEGIN
    -- Profilurile de amortizare, livrate si proprii (02.15 M1 3.6, ecranul m1-04).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Id, Code, Name, Method, DegressiveCoefficients, AcceleratedFirstYearPct, SwitchToLinear, StartConvention, StopConvention, RoundingMode,
           UnitsBasis, AllowedBooks, DefaultLifeMonths, IsSystem, IsActive, RowVersion
    FROM fa.DepreciationProfile
    ORDER BY IsSystem DESC, Code;
END;
