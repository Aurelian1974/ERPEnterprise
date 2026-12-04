CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_ReleaseAdvance
    @CompanyId  int,
    @Id         bigint,
    @Reason     nvarchar(500),
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Eliberarea comenzii oprite pentru avans fara incasare (V3 3.6), cu motiv (52013): doar comanda confirmata cu AdvanceHold (52201).
    -- Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NULLIF(LTRIM(RTRIM(@Reason)), N'') IS NULL
        THROW 52013, N'Eliberarea avansului cere un motiv.', 1;

    BEGIN TRANSACTION;
    DECLARE @Status tinyint, @Hold bit, @Current binary(8);
    SELECT @Status = [Status], @Hold = AdvanceHold, @Current = RowVersion FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Comanda nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Comanda a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 3 OR @Hold = 0
        THROW 52201, N'Comanda nu este oprită pentru avans.', 1;

    UPDATE sales.SalesOrder SET AdvanceHold = 0, AdvanceReleasedAt = SYSUTCDATETIME(), AdvanceReleasedBy = @UserId, AdvanceReleaseReason = LTRIM(RTRIM(@Reason)),
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;
    SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesOrder WHERE Id = @Id;
END;
