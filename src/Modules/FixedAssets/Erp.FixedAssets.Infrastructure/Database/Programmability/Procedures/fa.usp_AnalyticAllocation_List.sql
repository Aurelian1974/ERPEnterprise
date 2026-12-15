CREATE OR ALTER PROCEDURE fa.usp_AnalyticAllocation_List
    @CompanyId  int
AS
BEGIN
    -- Repartizarile pe analitice ale firmei (02.15 M4 3.1, pasul M4.1c), cele mai noi intai, cu numarul de fise si totalurile mutate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT h.Id, h.AllocationDate, h.Status, h.Notes, h.ReversalDate, h.ReversalReason, h.CreatedAt,
           ISNULL(t.AssetCount, 0) AS AssetCount, ISNULL(t.GrossValue, 0) AS GrossValue,
           ISNULL(t.AccumulatedDepreciation, 0) AS AccumulatedDepreciation, ISNULL(t.Impairment, 0) AS Impairment, h.RowVersion
    FROM fa.AnalyticAllocation AS h
    OUTER APPLY (
        SELECT COUNT(*) AS AssetCount, SUM(l.GrossValue) AS GrossValue, SUM(l.AccumulatedDepreciation) AS AccumulatedDepreciation,
               SUM(l.Impairment) AS Impairment
        FROM fa.AnalyticAllocationLine AS l
        WHERE l.AnalyticAllocationId = h.Id) AS t
    WHERE h.CompanyId = @CompanyId
    ORDER BY h.Id DESC;
END;
