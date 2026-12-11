CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_Effects
    @Id  bigint
AS
BEGIN
    -- Valorile la iesire ale documentului (02.15 M5 3.1), cate un rand pe linie si regim: folosite de validare si stornare pentru eveniment si nota.
    SET NOCOUNT ON;

    SELECT l.Id AS LineId, l.AssetId, a.InventoryNumber, l.AssetGroupId, l.CostCenterId, l.ParentLineId, l.IncomeAmount,
           k.BookCode, k.GrossValue, k.AccumulatedDepreciation, k.ExitDepreciation, k.ExitMonths, k.Impairment, k.RevaluationReserve, k.NetValue
    FROM fa.AssetDisposalLine AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    JOIN fa.AssetDisposalLineBook AS k ON k.AssetDisposalLineId = l.Id
    WHERE l.AssetDisposalId = @Id
    ORDER BY l.LineNumber, k.BookCode;
END;
