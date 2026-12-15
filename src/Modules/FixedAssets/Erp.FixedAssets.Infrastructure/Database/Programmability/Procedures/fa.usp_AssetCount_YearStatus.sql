CREATE OR ALTER PROCEDURE fa.usp_AssetCount_YearStatus
    @CompanyId  int,
    @Year       int
AS
BEGIN
    -- Starea inventarierii mijloacelor fixe a anului (02.15 M7 5, C3 „inventarierea mijloacelor fixe inchisa”; pasul M7.3): cate inventare cu
    -- mijloace fixe sunt inchise si cate deschise (in desfasurare sau validate) cu data in an, daca firma are mijloace fixe in evidenta si numarul
    -- ultimului inchis.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT
        (SELECT COUNT(*) FROM fa.AssetCount WHERE CompanyId = @CompanyId AND IncludeAssets = 1 AND Status = 4 AND YEAR(CountDate) = @Year) AS Closed,
        (SELECT COUNT(*) FROM fa.AssetCount WHERE CompanyId = @CompanyId AND IncludeAssets = 1 AND Status IN (2, 3) AND YEAR(CountDate) = @Year) AS [Open],
        CAST(CASE WHEN EXISTS (SELECT 1 FROM fa.Asset WHERE CompanyId = @CompanyId AND Status IN (1, 2, 3, 4)) THEN 1 ELSE 0 END AS bit) AS HasAssets,
        (SELECT TOP (1) Number FROM fa.AssetCount WHERE CompanyId = @CompanyId AND IncludeAssets = 1 AND Status = 4 AND YEAR(CountDate) = @Year
         ORDER BY ClosedAt DESC, Id DESC) AS LastClosedNumber;
END;
