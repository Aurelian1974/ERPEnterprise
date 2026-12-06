CREATE OR ALTER PROCEDURE core.usp_ApproverSubstitute_List
    @CompanyId int,
    @UserId    int = NULL,
    @Today     date
AS
BEGIN
    -- Inlocuitorii dintr-o firma (02.01, 3.4; A2), ai unui utilizator sau ai tuturor (@UserId NULL), cei curenti si viitori inaintea celor expirate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.Id, s.UserId, u.DisplayName AS UserName, s.SubstituteUserId, b.DisplayName AS SubstituteName, s.ValidFrom, s.ValidTo, s.Reason,
           CAST(IIF(@Today BETWEEN s.ValidFrom AND s.ValidTo, 1, 0) AS bit) AS IsCurrent, s.RowVersion
    FROM core.ApproverSubstitute AS s
    JOIN core.[User] AS u ON u.Id = s.UserId
    JOIN core.[User] AS b ON b.Id = s.SubstituteUserId
    WHERE s.CompanyId = @CompanyId AND (@UserId IS NULL OR s.UserId = @UserId)
    ORDER BY IIF(s.ValidTo < @Today, 1, 0), s.ValidFrom, s.Id;
END;
