CREATE OR ALTER PROCEDURE core.usp_NomenclatureImport_Get
    @BatchId int
AS
BEGIN
    -- Lotul cu propunerile si, pentru codurile NC8, cate articole si variante le folosesc (02.04 A6 3.7 pasul 2).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Id, [Year], SourceKind, FileName, Nomenclatures, Status, CreatedAt FROM core.NomenclatureImportBatch WHERE Id = @BatchId;

    SELECT l.Id, l.Nomenclature, l.ChangeKind, l.[Key], l.Code, l.Kind, l.OldNameRo, l.NewNameRo, l.OldSupplementaryUom, l.NewSupplementaryUom,
           l.OldParentKey, l.ParentKey, l.Replacements, l.ReplacementCode, l.ReviewItems, l.Decision, l.DecisionReason,
           CASE WHEN l.Nomenclature = 'CN' AND l.Kind = 5
                THEN (SELECT COUNT(*) FROM core.Item AS i WHERE i.CnCode = l.Code) + (SELECT COUNT(*) FROM core.ItemVariant AS v WHERE v.CnCode = l.Code)
                ELSE 0 END AS UsageCount
    FROM core.NomenclatureImportLine AS l
    WHERE l.BatchId = @BatchId
    ORDER BY l.Nomenclature, l.ChangeKind, ISNULL(l.SortOrder, 0), l.[Key];
END;
