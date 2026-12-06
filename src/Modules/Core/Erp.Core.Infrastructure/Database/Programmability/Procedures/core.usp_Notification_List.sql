CREATE OR ALTER PROCEDURE core.usp_Notification_List
    @UserId     int,
    @CompanyId  int = NULL,
    @UnreadOnly bit = 0,
    @Skip       int = 0,
    @Take       int = 20
AS
BEGIN
    -- Notificarile utilizatorului din firma curenta (si cele fara firma), cele mai noi intai; al doilea set = numarul celor necitite (clopotelul).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT n.Id, n.TypeCode, n.Title, n.Body, n.Link, n.EntityType, n.EntityId, n.CreatedAt, n.ReadAt
    FROM core.Notification AS n
    WHERE n.UserId = @UserId AND n.InApp = 1
      AND (n.CompanyId IS NULL OR n.CompanyId = @CompanyId)
      AND (@UnreadOnly = 0 OR n.ReadAt IS NULL)
    ORDER BY n.Id DESC
    OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY;

    SELECT COUNT(*) AS Unread
    FROM core.Notification AS n
    WHERE n.UserId = @UserId AND n.InApp = 1 AND n.ReadAt IS NULL AND (n.CompanyId IS NULL OR n.CompanyId = @CompanyId);
END;
