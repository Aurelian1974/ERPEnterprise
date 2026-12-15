CREATE OR ALTER PROCEDURE fa.usp_InUseSubledger_Balance
    @CompanyId int,
    @AsOf      date
AS
BEGIN
    -- Evidenta obiectelor de inventar in folosinta pentru concordanta C3 IN_USE (02.15 M6 9; pasul M6.3): valoarea tuturor pozitiilor la sfarsitul
    -- datei, din jurnal, pe cheia 0 (contul 8035 nu are gestiune). Fara miscari nu intoarce nimic.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT 0 AS KeyId, CAST(NULL AS nvarchar(200)) AS KeyName, SUM(m.ValueDelta) AS Amount
    FROM fa.InUseMovement AS m
    JOIN fa.InUseRecord AS r ON r.Id = m.InUseRecordId
    WHERE r.CompanyId = @CompanyId AND m.MovementDate <= @AsOf
    HAVING COUNT(*) > 0;
END;
