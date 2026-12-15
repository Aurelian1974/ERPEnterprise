CREATE OR ALTER PROCEDURE inv.usp_Reconciliation_Explained
    @CompanyId int,
    @AsOf      date
AS
BEGIN
    -- Diferentele explicate la o data (02.05, S7 3.3), pentru pasul de inchidere C3 (ISubledgerBalanceProvider): pe gestiune, linia din cea mai recenta
    -- rulare pana la @AsOf, daca e explicata; C3 o ignora doar cat timp diferenta sa la @AsOf e exact aceeasi.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT x.WarehouseId AS KeyId, x.Difference
    FROM (
        SELECT l.WarehouseId, l.Difference, l.IsExplained,
            ROW_NUMBER() OVER (PARTITION BY l.WarehouseId ORDER BY r.AtDate DESC, r.CreatedAt DESC, r.Id DESC) AS N
        FROM inv.ReconciliationLine AS l JOIN inv.ReconciliationRun AS r ON r.Id = l.ReconciliationRunId
        WHERE r.CompanyId = @CompanyId AND r.AtDate <= @AsOf
    ) AS x
    WHERE x.N = 1 AND x.IsExplained = 1;
END;
