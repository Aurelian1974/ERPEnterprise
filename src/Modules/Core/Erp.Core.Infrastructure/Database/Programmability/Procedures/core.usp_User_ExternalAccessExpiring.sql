CREATE OR ALTER PROCEDURE core.usp_User_ExternalAccessExpiring
    @Today date,
    @Days  int = 14
AS
BEGIN
    -- Utilizatorii externi activi al caror acces expira in urmatoarele @Days zile (02.01, 3.4: notificare la responsabil cu 14 zile inainte).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT u.Id AS UserId, u.UserName, u.DisplayName, u.SponsorUserId, u.ValidUntil
    FROM core.[User] AS u
    WHERE u.IsActive = 1 AND u.IsSystem = 0 AND u.IsEmployee = 0 AND u.SponsorUserId IS NOT NULL
      AND u.ValidUntil >= @Today AND u.ValidUntil <= DATEADD(day, @Days, @Today);
END;
