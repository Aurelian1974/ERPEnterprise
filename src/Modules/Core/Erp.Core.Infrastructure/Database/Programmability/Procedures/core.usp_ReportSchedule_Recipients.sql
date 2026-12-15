CREATE OR ALTER PROCEDURE core.usp_ReportSchedule_Recipients
    @ScheduleId int
AS
BEGIN
    -- Destinatarii inca activi ai unei programari (02.01, 3.5; A4.3), cu SubjectId-ul din care se incarca permisiunile lor. Un utilizator dezactivat sau
    -- expirat de la programare nu mai primeste raportul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date);
    SELECT u.Id AS UserId, u.SubjectId, u.DisplayName, u.Email
    FROM core.ReportScheduleRecipient AS r
    JOIN core.[User] AS u ON u.Id = r.UserId
    WHERE r.ScheduleId = @ScheduleId AND u.IsActive = 1 AND u.Email IS NOT NULL AND (u.ValidUntil IS NULL OR u.ValidUntil >= @Today)
    ORDER BY u.Id;
END;
