CREATE OR ALTER PROCEDURE sales.usp_Return_SetStatus
    @CompanyId  int,
    @Id         bigint,
    @Action     tinyint,
    @ValidUntil date = NULL,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Autorizarea returului (@Action 1: Ciorna -> Aprobat, valabila pana la @ValidUntil) si anularea lui (@Action 2: Ciorna sau Aprobat -> Anulat),
    -- 02.03, V6 3.1. Returul receptionat nu se mai anuleaza (52710). Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.CustomerReturn WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Returul nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Returul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF (@Action = 1 AND @Status <> 1) OR (@Action = 2 AND @Status NOT IN (1, 2)) OR @Action NOT IN (1, 2)
        THROW 52710, N'Returul nu mai este în starea care permite această acțiune.', 1;

    IF @Action = 1
        UPDATE sales.CustomerReturn SET [Status] = 2, ApprovedAt = SYSUTCDATETIME(), ApprovedBy = @UserId, ApprovalValidUntil = @ValidUntil,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    ELSE
        UPDATE sales.CustomerReturn SET [Status] = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    COMMIT;
    SELECT RowVersion FROM sales.CustomerReturn WHERE Id = @Id;
END;
