CREATE OR ALTER PROCEDURE sales.usp_CreditRelease_Revoke
    @CompanyId int,
    @Id        bigint,
    @Note      nvarchar(300) = NULL,
    @ActorId   int
AS
BEGIN
    -- Revocarea unei deblocari neconsumate (02.03, V1 4.3). Deblocare lipsa in firma: 52020; deja consumata sau revocata: 52007.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM sales.CreditRelease WHERE Id = @Id AND CompanyId = @CompanyId)
        THROW 52020, N'Deblocarea nu există în firmă.', 1;

    UPDATE sales.CreditRelease
    SET RevokedAt = SYSUTCDATETIME(), RevokedBy = @ActorId, RevokeNote = NULLIF(LTRIM(RTRIM(@Note)), N'')
    WHERE Id = @Id AND CompanyId = @CompanyId AND ConsumedAt IS NULL AND RevokedAt IS NULL;

    IF @@ROWCOUNT = 0
        THROW 52007, N'Deblocarea a fost deja consumată sau revocată.', 1;

    SELECT PartnerId FROM sales.CreditRelease WHERE Id = @Id;
END;
