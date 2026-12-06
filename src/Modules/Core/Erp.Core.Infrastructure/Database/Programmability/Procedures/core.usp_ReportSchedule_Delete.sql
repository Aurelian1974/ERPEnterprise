CREATE OR ALTER PROCEDURE core.usp_ReportSchedule_Delete
    @UserId    int,
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- Sterge o programare proprie impreuna cu destinatarii ei (02.01, 3.5; A4.3); 50065 daca nu exista sau nu e a utilizatorului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.ReportSchedule WHERE Id = @Id AND CompanyId = @CompanyId AND OwnerUserId = @UserId)
        THROW 50065, N'Programarea nu există sau nu vă aparține.', 1;

    DELETE FROM core.ReportScheduleRecipient WHERE ScheduleId = @Id;
    DELETE FROM core.ReportSchedule WHERE Id = @Id;
END;
