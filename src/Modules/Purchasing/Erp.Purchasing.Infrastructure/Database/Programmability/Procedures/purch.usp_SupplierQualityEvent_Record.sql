CREATE OR ALTER PROCEDURE purch.usp_SupplierQualityEvent_Record
    @CompanyId int,
    @PartnerId int,
    @Kind      tinyint,
    @SourceId  int,
    @Reference nvarchar(60),
    @EventDate date
AS
BEGIN
    -- Noteaza un eveniment de calitate pe furnizor (02.04, A7 5.2): lotul respins din carantina (1) sau retragerea cu sursa „furnizorul” (2).
    -- Idempotenta: acelasi lot sau aceeasi retragere se noteaza o singura data, deci retrimiterea evenimentului nu dubleaza randul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO purch.SupplierQualityEvent (CompanyId, PartnerId, Kind, SourceId, Reference, EventDate)
    SELECT @CompanyId, @PartnerId, @Kind, @SourceId, @Reference, @EventDate
    WHERE NOT EXISTS (SELECT 1 FROM purch.SupplierQualityEvent WITH (UPDLOCK, HOLDLOCK)
                      WHERE CompanyId = @CompanyId AND Kind = @Kind AND SourceId = @SourceId);
END;
GO
