CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_ReopenLine
    @CompanyId  int,
    @Id         bigint,
    @LineId     bigint,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Redeschide restul inchis manual al unei linii (V3 4.8): comanda Confirmata sau Inchisa (care revine in Confirmata); altfel 52201. Linia fara
    -- inchidere: 52018. Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Comanda nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Comanda a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (3, 4)
        THROW 52201, N'Se redeschide o linie a unei comenzi confirmate sau închise.', 1;
    IF NOT EXISTS (SELECT 1 FROM sales.SalesOrderLine WHERE Id = @LineId AND SalesOrderId = @Id AND ClosedQtyBase > 0)
        THROW 52018, N'Linia nu este a comenzii sau nu are rest închis.', 1;

    UPDATE sales.SalesOrderLine SET ClosedQtyBase = 0, ClosedReasonId = NULL, ClosedAt = NULL, ClosedBy = NULL WHERE Id = @LineId;
    UPDATE sales.SalesOrder SET [Status] = 3, ClosedAt = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    COMMIT;
    SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesOrder WHERE Id = @Id;
END;
