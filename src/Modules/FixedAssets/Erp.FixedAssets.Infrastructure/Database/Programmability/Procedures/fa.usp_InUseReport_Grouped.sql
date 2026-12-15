CREATE OR ALTER PROCEDURE fa.usp_InUseReport_Grouped
    @CompanyId  int,
    @AsOf       date,
    @GroupBy    tinyint
AS
BEGIN
    -- Raportul grupat „Obiecte in folosinta” (02.15 M6 10; pasul M7.4): pozitiile cu cantitate la sfarsitul datei, din jurnalul fa.InUseMovement,
    -- grupate dupa @GroupBy: 1 grupa articolului, 2 locatia, 3 centrul de cost, 4 vechimea darii (sub 1 an, 1-3 ani, peste 3 ani, din IssuedOn),
    -- 5 articolul. Locul si centrul de cost sunt cele curente ale pozitiei. Valoarea e soldul lui 8035 al pozitiilor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH Positions AS (
        SELECT r.Id, r.ItemId, r.LocationId, r.CostCenterId, r.IssuedOn, SUM(m.QuantityDelta) AS Quantity, SUM(m.ValueDelta) AS Value
        FROM fa.InUseRecord AS r
        JOIN fa.InUseMovement AS m ON m.InUseRecordId = r.Id
        WHERE r.CompanyId = @CompanyId AND m.MovementDate <= @AsOf
        GROUP BY r.Id, r.ItemId, r.LocationId, r.CostCenterId, r.IssuedOn
        HAVING SUM(m.QuantityDelta) <> 0
    ), Keyed AS (
        SELECT p.Quantity, p.Value, DATEDIFF(DAY, p.IssuedOn, @AsOf) AS AgeDays,
               CASE @GroupBy
                   WHEN 1 THEN CAST(it.ItemGroupId AS bigint)
                   WHEN 2 THEN CAST(p.LocationId AS bigint)
                   WHEN 3 THEN CAST(p.CostCenterId AS bigint)
                   WHEN 4 THEN CASE WHEN p.IssuedOn > DATEADD(YEAR, -1, @AsOf) THEN 1 WHEN p.IssuedOn > DATEADD(YEAR, -3, @AsOf) THEN 2 ELSE 3 END
                   ELSE CAST(p.ItemId AS bigint) END AS KeyId,
               CASE @GroupBy
                   WHEN 1 THEN ig.Name
                   WHEN 2 THEN loc.Name
                   WHEN 3 THEN cc.Name
                   WHEN 4 THEN NULL
                   ELSE it.Name END AS KeyName,
               CASE @GroupBy WHEN 1 THEN ig.Code WHEN 2 THEN loc.Code WHEN 3 THEN cc.Code WHEN 5 THEN it.Code ELSE NULL END AS KeyCode
        FROM Positions AS p
        JOIN core.Item AS it ON it.Id = p.ItemId
        LEFT JOIN core.ItemGroup AS ig ON ig.Id = it.ItemGroupId
        LEFT JOIN core.Location AS loc ON loc.Id = p.LocationId
        LEFT JOIN core.DimensionValue AS cc ON cc.Id = p.CostCenterId
    )
    SELECT KeyId, KeyCode, KeyName, COUNT(*) AS Positions, SUM(Quantity) AS Quantity, SUM(Value) AS Value, AVG(AgeDays) AS AverageAgeDays
    FROM Keyed
    GROUP BY KeyId, KeyCode, KeyName
    ORDER BY CASE WHEN KeyId IS NULL THEN 1 ELSE 0 END, KeyCode, KeyId;
END;
