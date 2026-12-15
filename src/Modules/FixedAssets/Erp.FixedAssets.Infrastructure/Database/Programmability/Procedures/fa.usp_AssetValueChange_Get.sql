CREATE OR ALTER PROCEDURE fa.usp_AssetValueChange_Get
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Documentul de modificare a valorii (ecranele m4-02 - m4-05): antetul cu tranzactia, motivul si investitia decontata; liniile cu fisa, componenta
    -- creata si sursa; regimurile fiselor cu valorile si durata curente (la ciorna, inainte de document) si sumele documentului din jurnal.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id, d.TransactionTypeId, tt.Code AS TransactionCode, tt.Behavior, d.ChangeKind, d.Number, d.DocumentDate, d.EffectiveMonth, d.ReasonId,
           r.Name AS ReasonName, d.ConstructionId, CASE WHEN c.Id IS NOT NULL THEN CONCAT(c.Number, N' · ', c.Name) END AS ConstructionName, d.Status,
           d.Notes, d.ValidatedAt, d.ReversalDate, d.ReversalReason, d.CreatedAt, d.CreatedBy, d.RowVersion
    FROM fa.AssetValueChange AS d
    JOIN core.TransactionType AS tt ON tt.Id = d.TransactionTypeId
    LEFT JOIN fa.AssetReason AS r ON r.Id = d.ReasonId
    LEFT JOIN fa.ConstructionInProgress AS c ON c.Id = d.ConstructionId
    WHERE d.Id = @Id AND d.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.AssetId, a.InventoryNumber, a.Name AS AssetName, a.Status AS AssetStatus, a.AssetGroupId, g.ComponentPolicy, l.BookCode,
           l.Amount, l.RemainingLifeMonths, l.AsComponent, l.ComponentName, l.ComponentAssetId, ca.InventoryNumber AS ComponentInventoryNumber,
           l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, l.NewAssetGroupId, l.NewDepreciationProfileId, l.NewSalvageValue, l.NewUnitsTotal,
           l.Notes, l.RecoverableValue, l.NewClassificationId, l.OldAssetGroupId, l.ReclassCause, l.TaxPriorYearsDifference, l.ReplacementCost
    FROM fa.AssetValueChangeLine AS l
    JOIN fa.AssetValueChange AS d ON d.Id = l.AssetValueChangeId AND d.CompanyId = @CompanyId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN fa.Asset AS ca ON ca.Id = l.ComponentAssetId
    WHERE l.AssetValueChangeId = @Id
    ORDER BY l.LineNumber;

    -- Regimurile fiselor documentului (si ale componentelor create): valorile curente si sumele documentului (fara randurile de storno).
    SELECT b.AssetId, b.BookCode, b.UsefulLifeMonths, ISNULL(v.GrossValue, 0) AS GrossValue, ISNULL(v.AccumulatedDepreciation, 0) AS AccumulatedDepreciation,
           ISNULL(v.Impairment, 0) AS Impairment, ISNULL(v.RevaluationReserve, 0) AS RevaluationReserve, ISNULL(v.DepreciatedMonths, 0) AS DepreciatedMonths,
           b.PriorDepreciationMonths, ISNULL(x.GrossDelta, 0) AS DocumentGrossDelta, ISNULL(x.ImpairmentDelta, 0) AS DocumentImpairmentDelta,
           ISNULL(x.DepreciationDelta, 0) AS DocumentDepreciationDelta, ISNULL(x.ReserveDelta, 0) AS DocumentReserveDelta
    FROM fa.AssetBook AS b
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = b.AssetId AND v.BookCode = b.BookCode
    OUTER APPLY (
        SELECT SUM(g.GrossDelta) AS GrossDelta, SUM(g.ImpairmentDelta) AS ImpairmentDelta, SUM(g.DepreciationDelta) AS DepreciationDelta,
               SUM(g.ReserveDelta) AS ReserveDelta
        FROM fa.AssetLedger AS g
        WHERE g.DocumentType = 'FixedAssets.AssetValueChange' AND g.DocumentId = @Id AND g.AssetId = b.AssetId AND g.BookCode = b.BookCode
          AND g.Id IN (SELECT MIN(y.Id) FROM fa.AssetLedger AS y
                                                    WHERE y.DocumentType = g.DocumentType AND y.DocumentId = g.DocumentId AND y.AssetId = g.AssetId
                                                      AND y.BookCode = g.BookCode AND y.MovementType = g.MovementType
                                                      AND ISNULL(y.DocumentLineId, 0) = ISNULL(g.DocumentLineId, 0))
    ) AS x
    WHERE EXISTS (SELECT 1 FROM fa.AssetValueChangeLine AS l JOIN fa.AssetValueChange AS d ON d.Id = l.AssetValueChangeId AND d.CompanyId = @CompanyId
                  WHERE l.AssetValueChangeId = @Id AND (l.AssetId = b.AssetId OR l.ComponentAssetId = b.AssetId))
    ORDER BY b.AssetId, b.BookCode;
END;
