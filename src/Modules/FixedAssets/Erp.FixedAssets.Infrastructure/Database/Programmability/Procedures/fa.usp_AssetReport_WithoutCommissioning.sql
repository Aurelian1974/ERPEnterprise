CREATE OR ALTER PROCEDURE fa.usp_AssetReport_WithoutCommissioning
    @CompanyId    int,
    @Today        date,
    @MinAgeDays   int = 0
AS
BEGIN
    -- Raportul „Fise fara PIF” (02.15 M2 10, 2 regula 4; pasul M2.7f): fisele in curs de punere in functiune (starea 1), cu vechimea de la data intrarii,
    -- intrarea care le-a adus, locul curent si valoarea pe regimul contabil; cele mai vechi intai. @MinAgeDays = 30 da fisele care cer atentie.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id, a.InventoryNumber, a.Name, g.Code AS AssetGroupCode, a.IntakeDate, DATEDIFF(DAY, a.IntakeDate, @Today) AS AgeDays,
           src.IntakeId, src.IntakeNumber, src.TransactionCode, l.Name AS LocationName,
           CASE WHEN e.Id IS NOT NULL THEN CONCAT(e.FirstName, N' ', e.LastName) END AS ResponsibleName, bk.GrossValue AS BookGross
    FROM fa.Asset AS a
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    OUTER APPLY (SELECT TOP (1) p.LocationId, p.ResponsibleEmployeeId FROM fa.AssetPlacement AS p WHERE p.AssetId = a.Id AND p.ValidTo IS NULL) AS pl
    LEFT JOIN core.Location AS l ON l.Id = pl.LocationId
    LEFT JOIN core.Employee AS e ON e.Id = pl.ResponsibleEmployeeId
    OUTER APPLY (
        SELECT TOP (1) ai.Id AS IntakeId, ai.Number AS IntakeNumber, t.Code AS TransactionCode
        FROM fa.AssetIntakeLine AS il
        JOIN fa.AssetIntake AS ai ON ai.Id = il.AssetIntakeId
        JOIN core.TransactionType AS t ON t.Id = ai.TransactionTypeId
        WHERE il.AssetId = a.Id
    ) AS src
    LEFT JOIN fa.vw_AssetBookBalance AS bk WITH (NOEXPAND) ON bk.AssetId = a.Id AND bk.BookCode = 'BOOK'
    WHERE a.CompanyId = @CompanyId AND a.Status = 1 AND a.IntakeDate <= DATEADD(DAY, -@MinAgeDays, @Today)
    ORDER BY a.IntakeDate, a.InventoryNumberKey;
END;
