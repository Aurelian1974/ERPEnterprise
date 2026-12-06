CREATE OR ALTER PROCEDURE core.usp_ReportView_Delete
    @UserId    int,
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- Sterge o vizualizare proprie (02.01, 3.5); 50061 daca nu exista sau nu e a utilizatorului. Programarile ei (si destinatarii lor) se sterg inaintea ei (A4.3).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.ReportView WHERE Id = @Id AND CompanyId = @CompanyId AND OwnerUserId = @UserId)
        THROW 50061, N'Vizualizarea nu există sau nu vă aparține.', 1;

    BEGIN TRANSACTION;
    DELETE FROM core.ReportScheduleRecipient WHERE ScheduleId IN (SELECT Id FROM core.ReportSchedule WHERE ReportViewId = @Id);
    DELETE FROM core.ReportSchedule WHERE ReportViewId = @Id;
    DELETE FROM core.ReportView WHERE Id = @Id;
    COMMIT TRANSACTION;
END;
