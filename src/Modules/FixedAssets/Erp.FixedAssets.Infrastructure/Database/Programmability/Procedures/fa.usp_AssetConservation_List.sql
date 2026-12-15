CREATE OR ALTER PROCEDURE fa.usp_AssetConservation_List
    @CompanyId  int,
    @Status     tinyint = NULL,
    @Open       bit = 0
AS
BEGIN
    -- Conservarile firmei (02.15 M4 3.3), cele mai noi intai: felul, luna efectului, fisele si cele inca in conservare. @Open = 1: numai punerile
    -- validate cu fise inca in conservare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.Number, c.DocumentDate, c.EffectiveMonth, tt.Code AS TransactionCode, c.ConservationKind, c.Status, r.Name AS ReasonName,
           c.ExpectedEndDate, x.AssetCount, x.OpenCount
    FROM fa.AssetConservation AS c
    JOIN core.TransactionType AS tt ON tt.Id = c.TransactionTypeId
    LEFT JOIN fa.AssetReason AS r ON r.Id = c.ReasonId
    CROSS APPLY (SELECT COUNT(*) AS AssetCount, SUM(CASE WHEN l.IsOpen = 1 THEN 1 ELSE 0 END) AS OpenCount
                 FROM fa.AssetConservationLine AS l WHERE l.AssetConservationId = c.Id) AS x
    WHERE c.CompanyId = @CompanyId
      AND (@Status IS NULL OR c.Status = @Status)
      AND (@Open = 0 OR (c.Status = 3 AND x.OpenCount > 0))
    ORDER BY c.DocumentDate DESC, c.Id DESC;
END;
