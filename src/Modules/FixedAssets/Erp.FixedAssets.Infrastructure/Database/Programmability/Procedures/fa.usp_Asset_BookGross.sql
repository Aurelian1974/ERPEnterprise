CREATE OR ALTER PROCEDURE fa.usp_Asset_BookGross
    @CompanyId  int,
    @Assets     fa.AssetIdList READONLY
AS
BEGIN
    -- Valoarea bruta BOOK curenta a fiselor firmei (valoarea de inventar din formularele M4, pasul M4.10).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id AS AssetId, ISNULL(v.GrossValue, 0) AS GrossValue
    FROM @Assets AS s
    JOIN fa.Asset AS a ON a.Id = s.Id AND a.CompanyId = @CompanyId
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = a.Id AND v.BookCode = 'BOOK';
END;
