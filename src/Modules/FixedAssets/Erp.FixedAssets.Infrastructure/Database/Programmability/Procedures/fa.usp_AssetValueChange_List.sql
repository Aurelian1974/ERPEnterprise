CREATE OR ALTER PROCEDURE fa.usp_AssetValueChange_List
    @CompanyId   int,
    @ChangeKind  varchar(20) = NULL,
    @Status      tinyint = NULL,
    @DateFrom    date = NULL,
    @DateTo      date = NULL
AS
BEGIN
    -- Documentele de modificare a valorii ale firmei (02.15 M4 3.2), cele mai noi intai: felul, luna efectului, numarul de fise si suma liniilor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id, d.Number, d.DocumentDate, d.EffectiveMonth, tt.Code AS TransactionCode, d.ChangeKind, d.Status, r.Name AS ReasonName,
           x.AssetCount, x.Amount
    FROM fa.AssetValueChange AS d
    JOIN core.TransactionType AS tt ON tt.Id = d.TransactionTypeId
    LEFT JOIN fa.AssetReason AS r ON r.Id = d.ReasonId
    CROSS APPLY (SELECT COUNT(DISTINCT l.AssetId) AS AssetCount, SUM(l.Amount) AS Amount
                 FROM fa.AssetValueChangeLine AS l WHERE l.AssetValueChangeId = d.Id) AS x
    WHERE d.CompanyId = @CompanyId
      AND (@ChangeKind IS NULL OR d.ChangeKind = @ChangeKind)
      AND (@Status IS NULL OR d.Status = @Status)
      AND (@DateFrom IS NULL OR d.DocumentDate >= @DateFrom)
      AND (@DateTo IS NULL OR d.DocumentDate <= @DateTo)
    ORDER BY d.DocumentDate DESC, d.Id DESC;
END;
