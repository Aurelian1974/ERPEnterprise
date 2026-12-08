CREATE OR ALTER PROCEDURE intg.usp_AnafCompany_InboxResult
    @CompanyId  int,
    @RunAt      datetime2(3),
    @SyncedUntil datetime2(3) = NULL,
    @Error      nvarchar(1000) = NULL
AS
BEGIN
    -- Rezultatul unei sincronizari (02.14, 4.4 pasul 4): reusita avanseaza InboxSyncedUntil (niciodata inapoi) si sterge eroarea; esecul pastreaza intervalul,
    -- numara rularile esuate la rand si pastreaza eroarea. Intoarce rularile esuate la rand.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE intg.AnafCompany
    SET InboxSyncedUntil = CASE WHEN @Error IS NULL AND (InboxSyncedUntil IS NULL OR InboxSyncedUntil < @SyncedUntil) THEN @SyncedUntil ELSE InboxSyncedUntil END,
        InboxFailures = CASE WHEN @Error IS NULL THEN 0 ELSE InboxFailures + 1 END,
        InboxLastError = LEFT(@Error, 1000), InboxLastRunAt = @RunAt
    WHERE CompanyId = @CompanyId;

    SELECT ISNULL((SELECT InboxFailures FROM intg.AnafCompany WHERE CompanyId = @CompanyId), 0) AS InboxFailures;
END;
