CREATE OR ALTER PROCEDURE fa.usp_AssetReport_ByResponsible
    @CompanyId   int,
    @EmployeeId  int,
    @AtDate      date
AS
BEGIN
    -- Raportul „Bunuri pe responsabil” (02.15 M4 10, M6 10; pasii M4.9, M6.5): fisele active ale persoanei la data ceruta (locul valabil atunci), cu
    -- locul, de cand le are si valoarea bruta BOOK curenta (Kind 'MF'), apoi obiectele de inventar in folosinta ei la data, din jurnal (Kind 'OB':
    -- numarul individual sau codul articolului, cantitatea si valoarea pozitiei). Anexa la fisa postului sau la lichidare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT 'MF' AS Kind, a.Id, a.InventoryNumber, a.Name, g.Code AS AssetGroupCode, a.SerialNumber, l.Name AS LocationName, p.ValidFrom AS Since,
           ISNULL(v.GrossValue, 0) AS BookGross, CAST(1 AS decimal(19,6)) AS Quantity, a.InventoryNumberKey AS SortKey
    FROM fa.AssetPlacement AS p
    JOIN fa.Asset AS a ON a.Id = p.AssetId AND a.CompanyId = @CompanyId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN core.Location AS l ON l.Id = p.LocationId
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = a.Id AND v.BookCode = 'BOOK'
    WHERE p.ResponsibleEmployeeId = @EmployeeId AND p.ValidFrom <= @AtDate AND (p.ValidTo IS NULL OR p.ValidTo > @AtDate)
      AND a.Status IN (1, 2, 3, 4)
    UNION ALL
    SELECT 'OB', x.Id, ISNULL(x.IndividualNumber, i.Code), i.Name, N'OB', NULL, l.Name, x.PlacedOn, x.Value, x.Quantity, i.Name
    FROM (SELECT r.Id, r.ItemId, r.LocationId, r.IndividualNumber, r.PlacedOn, SUM(m.QuantityDelta) AS Quantity, SUM(m.ValueDelta) AS Value
          FROM fa.InUseRecord AS r
          JOIN fa.InUseMovement AS m ON m.InUseRecordId = r.Id AND m.MovementDate <= @AtDate
          WHERE r.CompanyId = @CompanyId AND r.EmployeeId = @EmployeeId
          GROUP BY r.Id, r.ItemId, r.LocationId, r.IndividualNumber, r.PlacedOn
          HAVING SUM(m.QuantityDelta) <> 0) AS x
    JOIN core.Item AS i ON i.Id = x.ItemId
    LEFT JOIN core.Location AS l ON l.Id = x.LocationId
    ORDER BY Kind DESC, SortKey, Id;
END;
