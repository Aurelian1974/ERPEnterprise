CREATE OR ALTER PROCEDURE fa.usp_AssetRestructure_List
    @CompanyId  int,
    @Status     tinyint = NULL
AS
BEGIN
    -- Compunerile si descompunerile firmei (02.15 M4 3.4), cele mai noi intai: felul, sursele si fisele rezultate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.Number, r.DocumentDate, r.EffectiveMonth, tt.Code AS TransactionCode, r.RestructureKind, r.Status,
           (SELECT COUNT(*) FROM fa.AssetRestructureSource AS s WHERE s.AssetRestructureId = r.Id) AS SourceCount,
           (SELECT COUNT(*) FROM fa.AssetRestructureTarget AS t WHERE t.AssetRestructureId = r.Id) AS TargetCount
    FROM fa.AssetRestructure AS r
    JOIN core.TransactionType AS tt ON tt.Id = r.TransactionTypeId
    WHERE r.CompanyId = @CompanyId AND (@Status IS NULL OR r.Status = @Status)
    ORDER BY r.DocumentDate DESC, r.Id DESC;
END;
