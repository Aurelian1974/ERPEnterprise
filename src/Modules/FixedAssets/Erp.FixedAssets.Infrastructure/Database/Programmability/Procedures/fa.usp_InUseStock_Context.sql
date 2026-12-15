CREATE OR ALTER PROCEDURE fa.usp_InUseStock_Context
    @CompanyId          int,
    @SourceStockIssueId bigint,
    @VariantIds         nvarchar(max)
AS
BEGIN
    -- Contextul portului IInUseIssuePort (02.15 M6.2) pentru un bon de consum: tranzactia OBF-BC activa (a firmei inaintea celei livrate), darea existenta
    -- a bonului (ciorna sau validata) si articolele obiect de inventar (ItemType 9) ale variantelor date (lista JSON de Id-uri).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (1) t.Id
    FROM core.TransactionType AS t
    WHERE t.DocumentType = 'FixedAssets.InUseIssue' AND t.Behavior = 'InUse.FromStockIssue' AND t.IsActive = 1
      AND (t.CompanyId IS NULL OR t.CompanyId = @CompanyId)
    ORDER BY CASE WHEN t.CompanyId IS NULL THEN 1 ELSE 0 END, t.Id;

    SELECT TOP (1) d.Id
    FROM fa.InUseIssue AS d
    WHERE d.CompanyId = @CompanyId AND d.SourceStockIssueId = @SourceStockIssueId AND d.Status IN (1, 3);

    SELECT v.Id AS ItemVariantId, v.ItemId
    FROM OPENJSON(@VariantIds) WITH (Id int '$') AS j
    JOIN core.ItemVariant AS v ON v.Id = j.Id
    JOIN core.Item AS i ON i.Id = v.ItemId
    WHERE i.ItemType = 9;
END;
