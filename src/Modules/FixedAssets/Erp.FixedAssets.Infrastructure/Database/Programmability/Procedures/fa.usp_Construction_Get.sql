CREATE OR ALTER PROCEDURE fa.usp_Construction_Get
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Investitia in curs cu costurile ei (02.15 M2 3.5; ecranul m2-05): antetul cu grupa, proiectul, incadrarea propusa si totalurile, apoi costurile (si cele stornate).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.TransactionTypeId, t.Code AS TransactionCode, c.Number, c.Name, c.StartDate, c.AssetGroupId, g.Code AS AssetGroupCode, c.ProjectId,
           d.Code AS ProjectCode, d.Name AS ProjectName, c.TargetAssetGroupId, tg.Code AS TargetAssetGroupCode, c.TargetClassificationId,
           cl.Code AS TargetClassificationCode, c.Budget, c.AccumulatedAmount, c.SettledAmount, c.IfrsOnlyAmount, c.IfrsOnlySettled, c.Status, c.Notes, c.CreatedAt, c.CreatedBy, c.RowVersion
    FROM fa.ConstructionInProgress AS c
    JOIN core.TransactionType AS t ON t.Id = c.TransactionTypeId
    JOIN fa.AssetGroup AS g ON g.Id = c.AssetGroupId
    JOIN core.DimensionValue AS d ON d.Id = c.ProjectId
    LEFT JOIN fa.AssetGroup AS tg ON tg.Id = c.TargetAssetGroupId
    LEFT JOIN fa.AssetClassification AS cl ON cl.Id = c.TargetClassificationId
    WHERE c.Id = @Id AND c.CompanyId = @CompanyId;

    SELECT x.Id, x.TransactionTypeId, t.Code AS TransactionCode, x.CostKind, x.CostDate, x.Amount, x.Qty, x.Description, x.PartnerId, p.Name AS PartnerName,
           x.CostCenterId, x.SourceDocumentType, x.SourceDocumentId, x.SourceLineId, x.SourceDocumentRef, x.Status, x.ReversalDate, x.ReversalReason,
           x.IfrsOnly
    FROM fa.ConstructionCost AS x
    JOIN fa.ConstructionInProgress AS c ON c.Id = x.ConstructionId
    JOIN core.TransactionType AS t ON t.Id = x.TransactionTypeId
    LEFT JOIN core.Partner AS p ON p.Id = x.PartnerId
    WHERE x.ConstructionId = @Id AND c.CompanyId = @CompanyId
    ORDER BY x.CostDate, x.Id;
END;
