CREATE OR ALTER PROCEDURE fa.usp_AssetThreshold_List
    @CompanyId int
AS
BEGIN
    -- Istoricul pragului de incadrare (02.15 M1 3.7), cel mai recent primul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Id, ValidFrom, Amount, LegalReference
    FROM fa.AssetThreshold
    WHERE CompanyId = @CompanyId
    ORDER BY ValidFrom DESC;
END;
