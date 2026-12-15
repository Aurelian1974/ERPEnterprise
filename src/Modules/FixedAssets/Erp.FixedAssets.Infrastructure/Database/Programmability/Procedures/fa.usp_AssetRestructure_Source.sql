CREATE OR ALTER PROCEDURE fa.usp_AssetRestructure_Source
    @CompanyId   int,
    @Mode        tinyint,
    @Ids         nvarchar(max) = NULL,
    @Statuses    nvarchar(max) = NULL
AS
BEGIN
    -- Compunerea fiselor nepuse in functiune ca document sursa al PIF-ului (02.15 M4 3.4, raspunsul 10, plan 5.1): PIF-ul consuma tinta, o bucata.
    -- @Mode 1: compunerile in starile din @Statuses (JSON) cu tinta inca in curs de punere in functiune; @Mode 2: tintele compunerilor din @Ids (JSON),
    -- doar din firma data, cu starea documentului si cantitatea 1 (0 dupa stornare).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT r.Id AS DocumentId, r.Number, r.DocumentDate AS DocDate, r.Status
        FROM fa.AssetRestructure AS r
        WHERE r.CompanyId = @CompanyId AND r.RestructureKind = 'MERGE'
          AND (@Statuses IS NULL OR r.Status IN (SELECT TRY_CAST([value] AS tinyint) FROM OPENJSON(@Statuses)))
          AND EXISTS (SELECT 1 FROM fa.AssetRestructureTarget AS t JOIN fa.Asset AS a ON a.Id = t.AssetId
                      WHERE t.AssetRestructureId = r.Id AND a.Status = 1)
        ORDER BY r.DocumentDate DESC, r.Id DESC;
    ELSE IF @Mode = 2
        SELECT t.AssetRestructureId AS DocumentId, t.Id AS LineId, r.Status AS DocumentStatus,
               CAST(CASE WHEN a.Status = 9 THEN 0 ELSE 1 END AS decimal(19,6)) AS Qty, CONCAT(a.InventoryNumber, N' ', a.Name) AS Label, N'buc' AS Unit
        FROM fa.AssetRestructureTarget AS t
        JOIN fa.AssetRestructure AS r ON r.Id = t.AssetRestructureId
        JOIN fa.Asset AS a ON a.Id = t.AssetId
        WHERE r.CompanyId = @CompanyId AND r.RestructureKind = 'MERGE' AND r.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@Ids))
        ORDER BY t.AssetRestructureId, t.LineNumber;
END;
