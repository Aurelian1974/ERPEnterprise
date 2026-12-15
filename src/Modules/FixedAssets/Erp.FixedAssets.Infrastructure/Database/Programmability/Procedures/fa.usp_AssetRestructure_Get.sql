CREATE OR ALTER PROCEDURE fa.usp_AssetRestructure_Get
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Compunerea sau descompunerea (ecranele m4-07, m4-08): antetul; sursele cu soldurile BOOK curente; tintele cu fisa creata sau pastrata; dupa
    -- validare, sumele mutate pe fisa si regim (din jurnal, la validare).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.TransactionTypeId, tt.Code AS TransactionCode, r.RestructureKind, r.Number, r.DocumentDate, r.EffectiveMonth, r.Status, r.Notes,
           r.ValidatedAt, r.ReversalDate, r.ReversalReason, r.CreatedAt, r.CreatedBy, r.RowVersion, r.TargetAssetId,
           ta.InventoryNumber AS TargetInventoryNumber, ta.Name AS TargetName
    FROM fa.AssetRestructure AS r
    JOIN core.TransactionType AS tt ON tt.Id = r.TransactionTypeId
    LEFT JOIN fa.Asset AS ta ON ta.Id = r.TargetAssetId
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId;

    SELECT s.Id, s.LineNumber, s.AssetId, a.InventoryNumber, a.Name AS AssetName, a.Status AS AssetStatus, g.Code AS AssetGroupCode,
           ISNULL(v.GrossValue, 0) AS GrossValue, ISNULL(v.AccumulatedDepreciation, 0) AS AccumulatedDepreciation
    FROM fa.AssetRestructureSource AS s
    JOIN fa.AssetRestructure AS r ON r.Id = s.AssetRestructureId AND r.CompanyId = @CompanyId
    JOIN fa.Asset AS a ON a.Id = s.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = s.AssetId AND v.BookCode = 'BOOK'
    WHERE s.AssetRestructureId = @Id
    ORDER BY s.LineNumber;

    SELECT t.Id, t.LineNumber, t.KeepsSource, t.AssetId, a.InventoryNumber, COALESCE(a.Name, t.Name) AS Name, t.SharePercent, t.GrossAmount,
           t.LocationId, CASE WHEN l.Id IS NOT NULL THEN CONCAT(l.Code, N' · ', l.Name) END AS LocationName, t.ResponsibleEmployeeId, t.CostCenterId,
           t.RemainingLifeMonths
    FROM fa.AssetRestructureTarget AS t
    JOIN fa.AssetRestructure AS r ON r.Id = t.AssetRestructureId AND r.CompanyId = @CompanyId
    LEFT JOIN fa.Asset AS a ON a.Id = t.AssetId
    LEFT JOIN core.Location AS l ON l.Id = t.LocationId
    WHERE t.AssetRestructureId = @Id
    ORDER BY t.LineNumber;

    EXEC fa.usp_AssetRestructure_Effects @CompanyId = @CompanyId, @Id = @Id;
END;
