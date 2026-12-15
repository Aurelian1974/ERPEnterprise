CREATE OR ALTER PROCEDURE fa.usp_InUseSubledger_EmployeeBalance
    @CompanyId int,
    @AsOf      date
AS
BEGIN
    -- Evidenta obiectelor de inventar in folosinta pe persoana (02.15 M6.4, 65790; plan 5.1): valoarea pozitiilor la sfarsitul datei, din jurnal, pe
    -- angajatul pozitiei (NULL = pozitii fara persoana, de exemplu la depozitare). Pozitiile goale nu apar.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.EmployeeId, SUM(m.ValueDelta) AS Amount
    FROM fa.InUseMovement AS m
    JOIN fa.InUseRecord AS r ON r.Id = m.InUseRecordId
    WHERE r.CompanyId = @CompanyId AND m.MovementDate <= @AsOf
    GROUP BY r.EmployeeId
    HAVING SUM(m.ValueDelta) <> 0;
END;
