CREATE OR ALTER PROCEDURE core.usp_ReportSchedule_List
    @UserId       int,
    @CompanyId    int,
    @ReportViewId int = NULL
AS
BEGIN
    -- Programarile proprii ale utilizatorului (02.01, 3.5; A4.3), eventual ale unei vizualizari; al doilea set: destinatarii lor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.Id, s.ReportViewId, v.[Name] AS ViewName, v.ReportCode, s.Frequency, CONVERT(char(5), s.RunTime, 108) AS RunTime, s.[DayOfWeek], s.[DayOfMonth],
           s.Format, s.SendOnlyIfRows, s.IsActive, s.NextRunAt, s.LastRunAt, s.LastStatus, s.LastMessage, s.RowVersion
    FROM core.ReportSchedule AS s
    JOIN core.ReportView AS v ON v.Id = s.ReportViewId
    WHERE s.CompanyId = @CompanyId AND s.OwnerUserId = @UserId AND (@ReportViewId IS NULL OR s.ReportViewId = @ReportViewId)
    ORDER BY v.[Name], s.Id;

    SELECT r.ScheduleId, r.UserId, u.DisplayName, u.Email
    FROM core.ReportScheduleRecipient AS r
    JOIN core.ReportSchedule AS s ON s.Id = r.ScheduleId
    JOIN core.[User] AS u ON u.Id = r.UserId
    WHERE s.CompanyId = @CompanyId AND s.OwnerUserId = @UserId AND (@ReportViewId IS NULL OR s.ReportViewId = @ReportViewId)
    ORDER BY r.ScheduleId, u.DisplayName;
END;
