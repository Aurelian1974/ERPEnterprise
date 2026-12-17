CREATE OR ALTER PROCEDURE core.usp_PartnerBlock_Get
    @PartnerId int
AS
BEGIN
    -- Tab-ul „Blocare și credit” al partenerului (02.01, 3.6 punctul 6): blocarea (comuna tuturor firmelor). Fara rand =
    -- neblocat (RowVersion NULL la prima salvare).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ISNULL(b.BlockedFor, 0) AS BlockedFor, b.Reason, b.BlockedAt, u.DisplayName AS BlockedByName, b.RowVersion AS BlockRowVersion
    FROM core.Partner AS p
    LEFT JOIN core.PartnerBlock AS b ON b.PartnerId = p.Id
    LEFT JOIN core.[User] AS u ON u.Id = b.ModifiedBy AND b.BlockedFor > 0
    WHERE p.Id = @PartnerId;
END;
