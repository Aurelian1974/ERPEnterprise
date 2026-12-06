CREATE OR ALTER PROCEDURE core.usp_Notification_MarkRead
    @UserId    int,
    @CompanyId int = NULL,
    @Id        bigint = NULL
AS
BEGIN
    -- Marcheaza ca citita o notificare a utilizatorului (@Id) sau pe toate cele din firma curenta (@Id NULL). Intoarce cate randuri s-au schimbat;
    -- o notificare straina sau deja citita da 0, fara eroare (apasarea repetata e inofensiva).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE core.Notification SET ReadAt = SYSUTCDATETIME()
    WHERE UserId = @UserId AND InApp = 1 AND ReadAt IS NULL
      AND (CompanyId IS NULL OR CompanyId = @CompanyId)
      AND (@Id IS NULL OR Id = @Id);
    SELECT @@ROWCOUNT AS Changed;
END;
