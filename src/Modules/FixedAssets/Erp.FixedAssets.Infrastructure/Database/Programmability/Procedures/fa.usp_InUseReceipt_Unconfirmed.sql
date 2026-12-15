CREATE OR ALTER PROCEDURE fa.usp_InUseReceipt_Unconfirmed
    @CompanyId  int,
    @AtDate     date
AS
BEGIN
    -- Persoanele care nu au confirmat primirea in anul datei (02.15 M6 3.4, decizia 8; pasul 5.1): pozitiile in folosinta persoanei la data, din jurnal,
    -- fara confirmare in anul datei (aceeasi regula ca randul „De facut” din tabloul de bord). Un rand pe persoana: pozitiile, cele neconfirmate si
    -- ultima confirmare a persoanei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Year smallint = YEAR(@AtDate);

    WITH Held AS (
        SELECT r.Id, r.EmployeeId
        FROM fa.InUseRecord AS r
        JOIN fa.InUseMovement AS m ON m.InUseRecordId = r.Id AND m.MovementDate <= @AtDate
        WHERE r.CompanyId = @CompanyId AND r.EmployeeId IS NOT NULL
        GROUP BY r.Id, r.EmployeeId
        HAVING SUM(m.QuantityDelta) > 0)
    SELECT e.Id AS EmployeeId, e.EmployeeNo, CONCAT(e.FirstName, N' ', e.LastName) AS EmployeeName,
           COUNT(*) AS Positions,
           SUM(CASE WHEN c.InUseRecordId IS NULL THEN 1 ELSE 0 END) AS Unconfirmed,
           (SELECT MAX(k.ConfirmedOn) FROM fa.InUseReceiptConfirmation AS k WHERE k.CompanyId = @CompanyId AND k.EmployeeId = e.Id) AS LastConfirmedOn
    FROM Held AS h
    JOIN core.Employee AS e ON e.Id = h.EmployeeId
    LEFT JOIN fa.InUseReceiptConfirmation AS c ON c.InUseRecordId = h.Id AND c.ConfirmYear = @Year
    GROUP BY e.Id, e.EmployeeNo, e.FirstName, e.LastName
    HAVING SUM(CASE WHEN c.InUseRecordId IS NULL THEN 1 ELSE 0 END) > 0
    ORDER BY e.LastName, e.FirstName;
END;
