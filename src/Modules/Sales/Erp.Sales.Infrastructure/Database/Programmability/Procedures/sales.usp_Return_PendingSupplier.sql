CREATE OR ALTER PROCEDURE sales.usp_Return_PendingSupplier
    @CompanyId int
AS
BEGIN
    -- Liniile de retur cu decizia „retur la furnizor” (02.03, V6 3.2, 6), pentru propunerea de retur catre furnizor din Achizitii A4: marfa sta in
    -- gestiunea de retur, pe lotul livrat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT l.Id AS ReturnLineId, r.Id AS ReturnId, r.Number AS ReturnNumber, r.PartnerId AS CustomerId, r.WarehouseId, l.ItemVariantId, t.LotId, t.QtyBase,
           t.UnitCostRon, COALESCE(l.ReasonId, r.ReasonId) AS ReasonId, l.DispositionAt
    FROM sales.CustomerReturnLine AS l
    JOIN sales.CustomerReturn AS r ON r.Id = l.ReturnId
    JOIN sales.CustomerReturnLot AS t ON t.LineId = l.Id
    WHERE r.CompanyId = @CompanyId AND r.[Status] IN (3, 4, 5) AND l.Disposition = 3
    ORDER BY l.DispositionAt, l.Id;
END;
