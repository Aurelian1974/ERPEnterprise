CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_Get
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Iesirea (ecranul m5-03; M5 3.1): antetul cu tranzactia, motivul, partenerul si aprobarea; liniile (componentele cu linia parintelui); valorile
    -- pe linie si regim: dupa validare cele fixate la iesire, la ciorna estimarea la data documentului (soldul plus lunile planului curent pana la luna
    -- iesirii inca neinregistrate); comisia; materialele recuperate (pasul M5.2), cu gestiunea si intrarea NIR-REC pe antet.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Date date;
    SELECT @Status = Status, @Date = DocumentDate FROM fa.AssetDisposal WHERE Id = @Id AND CompanyId = @CompanyId;
    DECLARE @Month date = DATEFROMPARTS(YEAR(@Date), MONTH(@Date), 1);

    SELECT d.Id, d.TransactionTypeId, tt.Code AS TransactionCode, tt.Name AS TransactionName, d.DisposalKind, d.Number, d.DocumentDate, d.ReasonId,
           r.Name AS ReasonName, d.PartnerId, p.Name AS PartnerName, d.SourceDocumentType, d.SourceDocumentId, d.ApprovedAt, u.DisplayName AS ApprovedByName,
           d.Status, d.Notes, d.ValidatedAt, d.ReversalDate, d.ReversalReason, d.CreatedAt, d.CreatedBy, d.RecoveryWarehouseId, d.RecoveryStockDocumentId,
           d.RecoveryStockNumber, d.RowVersion, d.ContractRef, d.IsSponsorship, d.InvestmentAccountCode, d.ToInUseCause
    FROM fa.AssetDisposal AS d
    JOIN core.TransactionType AS tt ON tt.Id = d.TransactionTypeId
    LEFT JOIN fa.AssetReason AS r ON r.Id = d.ReasonId
    LEFT JOIN core.Partner AS p ON p.Id = d.PartnerId
    LEFT JOIN core.[User] AS u ON u.Id = d.ApprovedBy
    WHERE d.Id = @Id AND d.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.AssetId, a.InventoryNumber, a.Name AS AssetName, a.Status AS AssetStatus, ISNULL(l.AssetGroupId, a.AssetGroupId) AS AssetGroupId,
           g.Code AS AssetGroupCode, l.ParentLineId, pa.InventoryNumber AS ParentInventoryNumber, l.SourceLineId, l.IncomeAmount, l.PriorAssetStatus,
           l.IsPosted, l.ConditionNote, l.ContractValue
    FROM fa.AssetDisposalLine AS l
    JOIN fa.AssetDisposal AS d ON d.Id = l.AssetDisposalId AND d.CompanyId = @CompanyId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = ISNULL(l.AssetGroupId, a.AssetGroupId)
    LEFT JOIN fa.AssetDisposalLine AS pl ON pl.Id = l.ParentLineId
    LEFT JOIN fa.Asset AS pa ON pa.Id = pl.AssetId
    WHERE l.AssetDisposalId = @Id
    ORDER BY l.LineNumber;

    IF @Status = 1
        SELECT l.Id AS LineId, v.BookCode, v.GrossValue, v.AccumulatedDepreciation + ISNULL(x.Amount, 0) AS AccumulatedDepreciation,
               ISNULL(x.Amount, 0) AS ExitDepreciation, CAST(ISNULL(x.Months, 0) AS smallint) AS ExitMonths, v.Impairment, v.RevaluationReserve,
               v.GrossValue - v.AccumulatedDepreciation - ISNULL(x.Amount, 0) - v.Impairment AS NetValue
        FROM fa.AssetDisposalLine AS l
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = l.AssetId
        JOIN fa.AssetBook AS b ON b.AssetId = l.AssetId AND b.BookCode = v.BookCode
        OUTER APPLY (SELECT SUM(s.Amount) AS Amount, COUNT(*) AS Months
                     FROM fa.DepreciationSchedule AS s
                     WHERE s.AssetBookId = b.Id AND s.IsCurrent = 1 AND s.PeriodMonth <= @Month AND s.IsSuspended = 0 AND s.Amount > 0
                       AND a.Status IN (2, 3, 4) AND (b.IsSuspended = 0 OR b.SuspendedFrom > s.PeriodMonth)
                       AND NOT EXISTS (SELECT 1 FROM fa.AssetLedger AS g
                                       WHERE g.AssetId = l.AssetId AND g.BookCode = b.BookCode AND g.PeriodDate = s.PeriodMonth AND g.MovementType = 'DEPRECIATION'
                                       GROUP BY g.AssetId
                                       HAVING SUM(CAST(g.MonthsDelta AS int)) > 0 OR SUM(g.DepreciationDelta) <> 0)) AS x
        WHERE l.AssetDisposalId = @Id
        ORDER BY l.LineNumber, v.BookCode;
    ELSE
        SELECT k.AssetDisposalLineId AS LineId, k.BookCode, k.GrossValue, k.AccumulatedDepreciation, k.ExitDepreciation, k.ExitMonths, k.Impairment,
               k.RevaluationReserve, k.NetValue
        FROM fa.AssetDisposalLineBook AS k
        JOIN fa.AssetDisposalLine AS l ON l.Id = k.AssetDisposalLineId
        WHERE l.AssetDisposalId = @Id
        ORDER BY l.LineNumber, k.BookCode;

    SELECT m.EmployeeId, CONCAT(e.LastName, N' ', e.FirstName) AS EmployeeName, m.IsChairman, m.[Role]
    FROM fa.AssetDisposalMember AS m
    JOIN fa.AssetDisposal AS d ON d.Id = m.AssetDisposalId AND d.CompanyId = @CompanyId
    JOIN core.Employee AS e ON e.Id = m.EmployeeId
    WHERE m.AssetDisposalId = @Id
    ORDER BY m.IsChairman DESC, e.LastName, e.FirstName;

    SELECT r.Id, r.LineNumber, r.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, u.Code AS UomCode, r.Qty, r.UnitPrice, r.Amount
    FROM fa.AssetDisposalRecovery AS r
    JOIN fa.AssetDisposal AS d ON d.Id = r.AssetDisposalId AND d.CompanyId = @CompanyId
    JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    WHERE r.AssetDisposalId = @Id
    ORDER BY r.LineNumber;

    SELECT c.AssetId, c.Treatment, c.EmployeeId, CASE WHEN e.Id IS NULL THEN NULL ELSE CONCAT(e.LastName, N' ', e.FirstName) END AS EmployeeName,
           c.PartnerId, p.Name AS PartnerName, c.Amount, c.DueDate, c.DecisionRef, c.IsCalamity
    FROM fa.AssetDisposalCharge AS c
    JOIN fa.AssetDisposal AS d ON d.Id = c.AssetDisposalId AND d.CompanyId = @CompanyId
    LEFT JOIN core.Employee AS e ON e.Id = c.EmployeeId
    LEFT JOIN core.Partner AS p ON p.Id = c.PartnerId
    WHERE c.AssetDisposalId = @Id
    ORDER BY c.AssetId;
END;
