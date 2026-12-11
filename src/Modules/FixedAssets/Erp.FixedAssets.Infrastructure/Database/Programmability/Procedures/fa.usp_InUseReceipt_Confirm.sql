CREATE OR ALTER PROCEDURE fa.usp_InUseReceipt_Confirm
    @CompanyId  int,
    @UserId     int,
    @AtDate     date,
    @Records    fa.AssetIdList READONLY
AS
BEGIN
    -- Confirmarea primirii in „Bunurile mele” (02.15 M6 3.4, decizia 8; pasul M6.5): angajatul utilizatorului confirma pozitiile alese (toate ale lui,
    -- cu lista goala) in folosinta la data; o confirmare pe pozitie si pe an, cele deja confirmate in anul datei raman. 65757 utilizator fara angajat
    -- sau pozitie care nu e a lui la data. Intoarce cate pozitii au fost confirmate acum.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @EmployeeId int = (SELECT EmployeeId FROM core.[User] WHERE Id = @UserId);
    IF @EmployeeId IS NULL
        THROW 65757, N'Utilizatorul nu este legat de un angajat: nu are bunuri de confirmat.', 1;

    DECLARE @Mine TABLE (Id bigint NOT NULL PRIMARY KEY);
    INSERT INTO @Mine (Id)
    SELECT r.Id
    FROM fa.InUseRecord AS r
    JOIN fa.InUseMovement AS m ON m.InUseRecordId = r.Id AND m.MovementDate <= @AtDate
    WHERE r.CompanyId = @CompanyId AND r.EmployeeId = @EmployeeId
    GROUP BY r.Id
    HAVING SUM(m.QuantityDelta) <> 0;

    IF EXISTS (SELECT 1 FROM @Records AS x WHERE NOT EXISTS (SELECT 1 FROM @Mine AS y WHERE y.Id = x.Id))
        THROW 65757, N'Confirmați numai obiectele de inventar aflate în folosința dumneavoastră.', 1;

    DECLARE @Year smallint = YEAR(@AtDate);
    INSERT INTO fa.InUseReceiptConfirmation (CompanyId, InUseRecordId, EmployeeId, ConfirmYear, ConfirmedOn, ConfirmedBy)
    SELECT @CompanyId, y.Id, @EmployeeId, @Year, @AtDate, @UserId
    FROM @Mine AS y
    WHERE (NOT EXISTS (SELECT 1 FROM @Records) OR y.Id IN (SELECT Id FROM @Records))
      AND NOT EXISTS (SELECT 1 FROM fa.InUseReceiptConfirmation AS k WITH (UPDLOCK, HOLDLOCK) WHERE k.InUseRecordId = y.Id AND k.ConfirmYear = @Year);

    SELECT @@ROWCOUNT AS Confirmed;
END;
