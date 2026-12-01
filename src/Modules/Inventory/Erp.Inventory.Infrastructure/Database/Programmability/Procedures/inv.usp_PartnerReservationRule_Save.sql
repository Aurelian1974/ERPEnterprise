CREATE OR ALTER PROCEDURE inv.usp_PartnerReservationRule_Save
    @CompanyId  int,
    @PartnerId  int,
    @ExpiryDays smallint = NULL,
    @Priority   tinyint = NULL,
    @UserId     int
AS
BEGIN
    -- Regula de rezervare a unui client (02.05, S5 3.2, 7; decizia 3): durata rezervarii si prioritatea implicita, folosite la rezervarile noi.
    -- Fara durata si fara prioritate, regula se sterge. Partener inexistent: 54018.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId)
        THROW 54018, N'Partenerul nu există.', 1;

    IF @ExpiryDays IS NULL AND @Priority IS NULL
        DELETE FROM inv.PartnerReservationRule WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId;
    ELSE
        MERGE inv.PartnerReservationRule WITH (HOLDLOCK) AS target
        USING (SELECT @CompanyId AS CompanyId, @PartnerId AS PartnerId) AS source
        ON target.CompanyId = source.CompanyId AND target.PartnerId = source.PartnerId
        WHEN MATCHED THEN UPDATE SET ExpiryDays = @ExpiryDays, Priority = @Priority, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHEN NOT MATCHED THEN INSERT (CompanyId, PartnerId, ExpiryDays, Priority, CreatedBy) VALUES (@CompanyId, @PartnerId, @ExpiryDays, @Priority, @UserId);

    SELECT r.Id, r.PartnerId, p.Name AS PartnerName, r.ExpiryDays, r.Priority
    FROM inv.PartnerReservationRule AS r
    JOIN core.Partner AS p ON p.Id = r.PartnerId
    WHERE r.CompanyId = @CompanyId
    ORDER BY p.Name, r.Id;
END;
