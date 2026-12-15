CREATE OR ALTER PROCEDURE fa.usp_AnalyticAllocation_Accounting
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Sumele notei de repartizare (02.15 M4 3.1, pasul M4.1c): pe fiecare linie analiticul nou si soldurile mutate de pe contul sintetic, cu
    -- grupa si centrul de cost ale fisei la data repartizarii (pentru contul grupei si dimensiuni).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.LineNumber, l.AssetId, a.InventoryNumber, a.AssetGroupId, p.CostCenterId, l.AccountAnalytic, l.GrossValue, l.AccumulatedDepreciation,
           l.Impairment
    FROM fa.AnalyticAllocationLine AS l
    JOIN fa.AnalyticAllocation AS h ON h.Id = l.AnalyticAllocationId AND h.CompanyId = @CompanyId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    OUTER APPLY (
        SELECT TOP (1) pl.CostCenterId
        FROM fa.AssetPlacement AS pl
        WHERE pl.AssetId = l.AssetId
        ORDER BY CASE WHEN pl.ValidFrom <= h.AllocationDate THEN 0 ELSE 1 END,
                 CASE WHEN pl.ValidFrom <= h.AllocationDate THEN pl.ValidFrom END DESC, pl.ValidFrom) AS p
    WHERE l.AnalyticAllocationId = @Id
    ORDER BY l.LineNumber;
END;
