CREATE OR ALTER PROCEDURE fa.usp_AssetReport_ByResponsible
    @CompanyId   int,
    @EmployeeId  int,
    @AtDate      date
AS
BEGIN
    -- Raportul „Bunuri pe responsabil” (02.15 M4 10; pasul M4.9): fisele active ale persoanei la data ceruta (locul valabil atunci), cu locul, de cand
    -- le are si valoarea bruta BOOK curenta (anexa la fisa postului sau la lichidare). Obiectele de inventar se adauga cu M6.
    SET NOCOUNT ON;

    SELECT a.Id, a.InventoryNumber, a.Name, g.Code AS AssetGroupCode, a.SerialNumber, l.Name AS LocationName, p.ValidFrom AS Since,
           ISNULL(v.GrossValue, 0) AS BookGross
    FROM fa.AssetPlacement AS p
    JOIN fa.Asset AS a ON a.Id = p.AssetId AND a.CompanyId = @CompanyId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN core.Location AS l ON l.Id = p.LocationId
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = a.Id AND v.BookCode = 'BOOK'
    WHERE p.ResponsibleEmployeeId = @EmployeeId AND p.ValidFrom <= @AtDate AND (p.ValidTo IS NULL OR p.ValidTo > @AtDate)
      AND a.Status IN (1, 2, 3, 4)
    ORDER BY a.InventoryNumberKey;
END;
