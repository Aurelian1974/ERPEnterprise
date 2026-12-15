CREATE OR ALTER PROCEDURE fa.usp_AssetReport_Conservations
    @CompanyId  int,
    @Month      date
AS
BEGIN
    -- Raportul „Bunuri in conservare” (02.15 M4 10; pasul M4.9): liniile deschise ale punerilor validate, cu documentul, de cand, regimurile suspendate
    -- (masca 1 BOOK, 2 TAX, 4 IFRS), lunile suspendate pana la @Month (cu care se va prelungi durata) si data estimata a repunerii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id, a.InventoryNumber, a.Name, g.Code AS AssetGroupCode, c.Id AS ConservationId, c.Number, c.DocumentDate, r.Name AS ReasonName,
           l.SuspendedFrom, ISNULL(l.SuspendedBooks, 0) AS SuspendedBooks,
           CASE WHEN l.SuspendedFrom IS NULL OR l.SuspendedFrom >= @Month THEN 0 ELSE DATEDIFF(MONTH, l.SuspendedFrom, @Month) END AS SuspendedMonths,
           c.ExpectedEndDate, ISNULL(v.GrossValue, 0) AS BookGross
    FROM fa.AssetConservationLine AS l
    JOIN fa.AssetConservation AS c ON c.Id = l.AssetConservationId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN fa.AssetReason AS r ON r.Id = c.ReasonId
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = a.Id AND v.BookCode = 'BOOK'
    WHERE c.CompanyId = @CompanyId AND c.Status = 3 AND c.ConservationKind = 'START' AND l.IsOpen = 1
    ORDER BY l.SuspendedFrom, a.InventoryNumberKey;
END;
