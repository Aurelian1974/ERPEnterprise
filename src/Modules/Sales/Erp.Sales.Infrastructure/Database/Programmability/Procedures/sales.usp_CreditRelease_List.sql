CREATE OR ALTER PROCEDURE sales.usp_CreditRelease_List
    @CompanyId  int,
    @PartnerId  int = NULL,
    @OnlyOpen   bit = 0,
    @Now        datetime2(0),
    @UserId     int,
    @OnDate     date
AS
BEGIN
    -- Deblocarile creditului din firma (02.03, V1 4.3), optional ale unui client sau doar cele deschise (nici consumate, nici revocate, neexpirate),
    -- cu starea: 1 deschisa · 2 consumata · 3 revocata · 4 expirata. Vizibilitatea pe portofoliu se aplica (V1 3.7).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));

    SELECT r.Id, r.PartnerId, p.Name AS PartnerName, r.DocumentType, r.DocumentId, r.DocumentRef, r.Amount, r.ValidUntil, r.ReasonCodeId, c.Code AS ReasonCode,
           r.Note, r.GrantedBy, u.DisplayName AS GrantedByName, r.GrantedAt, r.ConsumedAt, r.ConsumedDocumentType, r.ConsumedDocumentId, r.RevokedAt,
           CAST(CASE WHEN r.ConsumedAt IS NOT NULL THEN 2 WHEN r.RevokedAt IS NOT NULL THEN 3 WHEN r.ValidUntil < @Now THEN 4 ELSE 1 END AS tinyint) AS State
    FROM sales.CreditRelease AS r
    JOIN core.Partner AS p ON p.Id = r.PartnerId
    JOIN sales.ReasonCode AS c ON c.Id = r.ReasonCodeId
    JOIN core.[User] AS u ON u.Id = r.GrantedBy
    WHERE r.CompanyId = @CompanyId AND (@PartnerId IS NULL OR r.PartnerId = @PartnerId)
      AND (@OnlyOpen = 0 OR (r.ConsumedAt IS NULL AND r.RevokedAt IS NULL AND r.ValidUntil >= @Now))
      AND (@Scope = 1 OR r.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @OnDate)))
    ORDER BY r.GrantedAt DESC;
END;
