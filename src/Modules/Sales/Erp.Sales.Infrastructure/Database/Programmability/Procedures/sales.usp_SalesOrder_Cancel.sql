CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_Cancel
    @CompanyId  int,
    @Id         bigint,
    @ReasonId   int = NULL,
    @Note       nvarchar(500) = NULL,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Anuleaza comanda (V3 4.8): din Ciorna sau Confirmata (altfel 52201; documentele din aval le verifica aplicatia, 52216), cu motiv activ de tip 7 si nota
    -- ceruta de motiv (52013). Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Comanda nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Comanda a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (1, 2, 3)
        THROW 52201, N'Comanda este deja închisă sau anulată.', 1;
    DECLARE @RequiresNote bit = (SELECT RequiresNote FROM sales.ReasonCode WHERE Id = @ReasonId AND Kind = 7 AND IsActive = 1);
    IF @RequiresNote IS NULL OR (@RequiresNote = 1 AND NULLIF(LTRIM(RTRIM(@Note)), N'') IS NULL)
        THROW 52013, N'Alegeți motivul anulării (și completați nota, dacă motivul o cere).', 1;

    UPDATE sales.SalesOrder SET [Status] = 9, CancelledAt = SYSUTCDATETIME(), CancelReasonId = @ReasonId, CancelNote = NULLIF(LTRIM(RTRIM(@Note)), N''),
        CreditHold = 0, AdvanceHold = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;
    SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesOrder WHERE Id = @Id;
END;
