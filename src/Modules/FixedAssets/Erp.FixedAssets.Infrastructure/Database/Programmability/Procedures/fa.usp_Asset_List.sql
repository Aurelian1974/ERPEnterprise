CREATE OR ALTER PROCEDURE fa.usp_Asset_List
    @CompanyId             int,
    @Search                nvarchar(100) = NULL,
    @Scope                 tinyint = 1,
    @AssetGroupId          int = NULL,
    @LocationId            int = NULL,
    @ResponsibleEmployeeId int = NULL,
    @WithoutCommissioning  bit = 0,
    @BelowThreshold        bit = 0,
    @WarrantyFrom          date = NULL,
    @WarrantyTo            date = NULL,
    @Page                  int = 1,
    @PageSize              int = 50
AS
BEGIN
    -- Lista fiselor (02.15 M2 11, ecranul m2-01), paginata pe server: cautarea dupa prefixul numarului de inventar sau al denumirii (NameSearch, fara
    -- diacritice) ori dupa seria exacta; Scope 1 active (in curs de PIF, in functiune, in conservare, amortizate complet), 2 inchise (compuse, iesite,
    -- anulate), 0 toate; fisele-ciorna (starea 0) nu apar. Valorile curente pe regimul contabil si fiscal vin din fa.vw_AssetBookBalance.
    -- Trei seturi: pagina, totalurile filtrului si numaratorile filtrelor rapide pe fisele active (fara PIF, sub prag, garantie care expira in 60 de zile de la
    -- @WarrantyFrom, ziua curenta).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Text nvarchar(100) = NULLIF(LTRIM(RTRIM(@Search)), N'');
    DECLARE @Pattern nvarchar(110) = REPLACE(REPLACE(REPLACE(@Text, N'[', N'[[]'), N'%', N'[%]'), N'_', N'[_]') + N'%';
    IF @Page < 1 SET @Page = 1;
    IF @PageSize NOT BETWEEN 1 AND 200 SET @PageSize = 50;

    CREATE TABLE #F (Id bigint NOT NULL PRIMARY KEY);
    INSERT INTO #F (Id)
    SELECT a.Id
    FROM fa.Asset AS a
    OUTER APPLY (SELECT TOP (1) p.LocationId, p.ResponsibleEmployeeId FROM fa.AssetPlacement AS p WHERE p.AssetId = a.Id AND p.ValidTo IS NULL) AS pl
    WHERE a.CompanyId = @CompanyId AND a.Status <> 0
      AND (@Scope = 0 OR (@Scope = 1 AND a.Status IN (1, 2, 3, 4)) OR (@Scope = 2 AND a.Status IN (7, 8, 9)))
      AND (@Text IS NULL OR a.InventoryNumberKey LIKE UPPER(@Pattern) OR a.NameSearch LIKE @Pattern OR a.SerialNumber = @Text)
      AND (@AssetGroupId IS NULL OR a.AssetGroupId = @AssetGroupId)
      AND (@LocationId IS NULL OR pl.LocationId = @LocationId)
      AND (@ResponsibleEmployeeId IS NULL OR pl.ResponsibleEmployeeId = @ResponsibleEmployeeId)
      AND (@WithoutCommissioning = 0 OR a.Status = 1)
      AND (@BelowThreshold = 0 OR a.BelowThreshold = 1)
      AND (@WarrantyTo IS NULL OR a.WarrantyUntil BETWEEN @WarrantyFrom AND @WarrantyTo);

    SELECT a.Id, a.InventoryNumber, a.Name, a.SerialNumber, g.Code AS AssetGroupCode, a.Status, a.BelowThreshold, a.CommissioningDate, a.WarrantyUntil,
           l.Name AS LocationName, CASE WHEN e.Id IS NOT NULL THEN CONCAT(e.FirstName, N' ', e.LastName) END AS ResponsibleName,
           bk.GrossValue AS BookGross, bk.AccumulatedDepreciation AS BookDepreciation,
           bk.GrossValue - bk.AccumulatedDepreciation - bk.Impairment AS BookNet,
           tx.GrossValue - tx.AccumulatedDepreciation - tx.Impairment AS TaxNet
    FROM #F AS f
    JOIN fa.Asset AS a ON a.Id = f.Id
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    OUTER APPLY (SELECT TOP (1) p.LocationId, p.ResponsibleEmployeeId FROM fa.AssetPlacement AS p WHERE p.AssetId = a.Id AND p.ValidTo IS NULL) AS pl
    LEFT JOIN core.Location AS l ON l.Id = pl.LocationId
    LEFT JOIN core.Employee AS e ON e.Id = pl.ResponsibleEmployeeId
    LEFT JOIN fa.vw_AssetBookBalance AS bk WITH (NOEXPAND) ON bk.AssetId = a.Id AND bk.BookCode = 'BOOK'
    LEFT JOIN fa.vw_AssetBookBalance AS tx WITH (NOEXPAND) ON tx.AssetId = a.Id AND tx.BookCode = 'TAX'
    ORDER BY a.InventoryNumberKey
    OFFSET (@Page - 1) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY;

    SELECT COUNT(*) AS Total, ISNULL(SUM(bk.GrossValue), 0) AS BookGross, ISNULL(SUM(bk.AccumulatedDepreciation), 0) AS BookDepreciation,
           ISNULL(SUM(bk.GrossValue - bk.AccumulatedDepreciation - bk.Impairment), 0) AS BookNet
    FROM #F AS f
    LEFT JOIN fa.vw_AssetBookBalance AS bk WITH (NOEXPAND) ON bk.AssetId = f.Id AND bk.BookCode = 'BOOK';

    SELECT SUM(CASE WHEN a.Status = 1 THEN 1 ELSE 0 END) AS WithoutCommissioning,
           SUM(CASE WHEN a.BelowThreshold = 1 THEN 1 ELSE 0 END) AS BelowThreshold,
           SUM(CASE WHEN a.WarrantyUntil BETWEEN @WarrantyFrom AND DATEADD(DAY, 60, @WarrantyFrom) THEN 1 ELSE 0 END) AS WarrantyExpiring
    FROM fa.Asset AS a
    WHERE a.CompanyId = @CompanyId AND a.Status IN (1, 2, 3, 4);
END;
