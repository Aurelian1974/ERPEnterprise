CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_Delete
    @CompanyId  int,
    @Id         bigint,
    @RowVersion binary(8)
AS
BEGIN
    -- Sterge o ciorna fara numar (V3 3.5); confirmata sau mai departe: 52201. Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Number nvarchar(30), @Current binary(8);
    SELECT @Status = [Status], @Number = Number, @Current = RowVersion FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Comanda nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Comanda a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1 OR @Number IS NOT NULL
        THROW 52201, N'Doar o ciornă fără număr se șterge; comanda confirmată se anulează.', 1;

    DELETE s FROM sales.SalesOrderSchedule AS s JOIN sales.SalesOrderLine AS l ON l.Id = s.LineId WHERE l.SalesOrderId = @Id;
    DELETE FROM sales.SalesOrderLine WHERE SalesOrderId = @Id;
    UPDATE sales.SalesOrderImportMessage SET SalesOrderId = NULL WHERE SalesOrderId = @Id;
    DELETE FROM sales.SalesOrder WHERE Id = @Id;
    COMMIT;
END;
