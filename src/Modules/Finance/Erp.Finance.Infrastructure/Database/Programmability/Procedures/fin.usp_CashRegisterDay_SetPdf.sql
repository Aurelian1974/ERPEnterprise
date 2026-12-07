CREATE OR ALTER PROCEDURE fin.usp_CashRegisterDay_SetPdf
    @Id           int,
    @AttachmentId int,
    @UserId       int
AS
BEGIN
    -- Leaga PDF-ul registrului de ziua inchisa (F1 4.2 pasul 3), o singura data pe inchidere; intoarce 1 daca s-a legat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE fin.CashRegisterDay
    SET RegisterAttachmentId = @AttachmentId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id AND Status = 2 AND RegisterAttachmentId IS NULL;

    SELECT CAST(@@ROWCOUNT AS int);
END;
