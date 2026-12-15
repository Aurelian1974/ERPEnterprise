CREATE OR ALTER PROCEDURE fa.usp_AssetReport_NumberRegister
    @CompanyId          int,
    @Search             nvarchar(100) = NULL,
    @IncludeDisposed    bit = 1,
    @IncludeCancelled   bit = 1,
    @IncludeComponents  bit = 1,
    @Offset             int = 0,
    @Take               int = 100,
    @Year               int = NULL
AS
BEGIN
    -- Registrul numerelor de inventar (02.15 M7 3.5; pasul M7.4; ecranul m7-06): numerele alocate in ordine, cu denumirea, data alocarii (data
    -- intrarii), documentul de intrare, grupa, situatia si iesirea; inclusiv fisele iesite, compuse sau anulate si componentele (filtrele). Cautarea:
    -- prefixul numarului sau al denumirii (SARGable pe InventoryNumberKey si NameSearch). Pagina @Offset/@Take, cu numarul total pe fiecare rand;
    -- al doilea set: rezumatul firmei (ultimul numar, numere, iesite in anul curent, anulate). Plan 5.1 (sesiunea 6, E7): momentul alocarii
    -- (InventoryNumberAllocatedAt, NULL la fisele numerotate inainte), codul de clasificare, locul curent si seria, pentru formularul 14-2-1.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Prefix nvarchar(101) = NULLIF(LTRIM(RTRIM(@Search)), N'') + N'%';

    SELECT a.Id AS AssetId, a.InventoryNumber, a.Name, a.IntakeDate, a.Status, a.DisposalDate, a.ParentAssetId, p.InventoryNumber AS ParentInventoryNumber,
           g.Code AS AssetGroupCode, i.Id AS IntakeId, i.Number AS IntakeNumber, t.Code AS IntakeTransactionCode, COUNT(*) OVER () AS TotalCount,
           a.InventoryNumberAllocatedAt AS AllocatedAt, c.Code AS ClassificationCode, loc.Name AS LocationName, a.SerialNumber
    FROM fa.Asset AS a
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN fa.Asset AS p ON p.Id = a.ParentAssetId
    OUTER APPLY (SELECT TOP (1) ai.Id, ai.Number, ai.TransactionTypeId
                 FROM fa.AssetIntakeLine AS il JOIN fa.AssetIntake AS ai ON ai.Id = il.AssetIntakeId
                 WHERE il.AssetId = a.Id ORDER BY ai.Id) AS i
    LEFT JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
    LEFT JOIN fa.AssetClassification AS c ON c.Id = a.ClassificationId
    OUTER APPLY (SELECT TOP (1) pl0.LocationId FROM fa.AssetPlacement AS pl0
                 WHERE pl0.AssetId = a.Id ORDER BY pl0.ValidFrom DESC, pl0.Id DESC) AS pl
    LEFT JOIN core.Location AS loc ON loc.Id = pl.LocationId
    WHERE a.CompanyId = @CompanyId AND a.InventoryNumber IS NOT NULL
      AND (@IncludeDisposed = 1 OR a.Status NOT IN (7, 8))
      AND (@IncludeCancelled = 1 OR a.Status <> 9)
      AND (@IncludeComponents = 1 OR a.ParentAssetId IS NULL)
      AND (@Prefix IS NULL OR a.InventoryNumberKey LIKE UPPER(@Prefix) OR a.NameSearch LIKE @Prefix)
    ORDER BY a.InventoryNumberKey
    OFFSET @Offset ROWS FETCH NEXT @Take ROWS ONLY
    OPTION (RECOMPILE);

    SELECT MAX(a.InventoryNumber) AS LastNumber, COUNT(*) AS Numbers,
           SUM(CASE WHEN a.Status IN (7, 8) AND YEAR(a.DisposalDate) = @Year THEN 1 ELSE 0 END) AS DisposedThisYear,
           SUM(CASE WHEN a.Status = 9 THEN 1 ELSE 0 END) AS Cancelled
    FROM fa.Asset AS a
    WHERE a.CompanyId = @CompanyId AND a.InventoryNumber IS NOT NULL AND a.ParentAssetId IS NULL;
END;
