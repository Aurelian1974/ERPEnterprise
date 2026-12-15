CREATE OR ALTER PROCEDURE core.usp_Notification_Recipients
    @CompanyId int = NULL,
    @RoleCode  nvarchar(50) = NULL,
    @RoleId    int = NULL,
    @UserIds   nvarchar(max) = NULL
AS
BEGIN
    -- Destinatarii unei notificari (02.01, 4.7): utilizatorii dati (JSON cu id-uri) sau cei activi care au rolul (dupa cod sau dupa id) in firma (sau pe toata instalarea).
    -- Intoarce si adresa de email si preferintele, ca serviciul sa aplice alegerile fiecaruia. Utilizatorii dezactivati sau cu accesul expirat sunt omisi.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date);

    SELECT DISTINCT u.Id AS UserId, u.Email, u.NotificationPreferences
    FROM core.[User] AS u
    WHERE u.IsActive = 1
      AND (u.ValidFrom IS NULL OR u.ValidFrom <= @Today)
      AND (u.ValidUntil IS NULL OR u.ValidUntil >= @Today)
      AND (
            (@UserIds IS NOT NULL AND u.Id IN (SELECT CAST(j.value AS int) FROM OPENJSON(@UserIds) AS j))
         OR ((@RoleCode IS NOT NULL OR @RoleId IS NOT NULL) AND EXISTS (
                SELECT 1
                FROM core.UserRoleAssignment AS a
                JOIN core.Role AS r ON r.Id = a.RoleId
                WHERE a.UserId = u.Id AND (r.Code = @RoleCode OR r.Id = @RoleId) AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId)))
          );
END;
