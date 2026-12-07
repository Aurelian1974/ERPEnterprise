CREATE OR ALTER PROCEDURE fin.usp_ProfitAppropriation_SetAttachment
    @CompanyId     int,
    @Id            int,
    @AttachmentId  int,
    @UserId        int
AS
BEGIN
    -- Ataseaza hotararea AGA la repartizare (Fin 1.27); fisierul e deja in core.Attachment (regulile SEC-05).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE fin.ProfitAppropriation SET AttachmentId = @AttachmentId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @@ROWCOUNT = 0
        THROW 51901, N'Repartizarea nu există.', 1;
END;
