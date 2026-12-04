CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_CloseLines
    @CompanyId  int,
    @Id         bigint,
    @LineIds    nvarchar(max) = NULL,
    @ReasonId   int,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Inchide restul deschis al liniilor date (toate liniile de articol, daca @LineIds lipseste) cu un motiv activ de tip 2 (V3 4.8; 52013). Doar din
    -- Confirmata (52201). Restul e cantitatea fara ce s-a livrat net (V4 3.3); avizele in ciorna si dispozitiile in pregatire o pastreaza (52215). Cand nicio linie de articol nu mai are
    -- rest, comanda devine Inchisa. Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Comanda nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Comanda a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 3
        THROW 52201, N'Se închid liniile unei comenzi confirmate.', 1;
    IF NOT EXISTS (SELECT 1 FROM sales.ReasonCode WHERE Id = @ReasonId AND Kind = 2 AND IsActive = 1)
        THROW 52013, N'Alegeți motivul închiderii liniei.', 1;

    DECLARE @Ids TABLE (Id bigint PRIMARY KEY);
    IF @LineIds IS NULL
        INSERT INTO @Ids SELECT Id FROM sales.SalesOrderLine WHERE SalesOrderId = @Id AND LineKind = 1;
    ELSE
        INSERT INTO @Ids SELECT DISTINCT CAST([value] AS bigint) FROM OPENJSON(@LineIds);
    IF EXISTS (SELECT 1 FROM @Ids AS i WHERE NOT EXISTS (SELECT 1 FROM sales.SalesOrderLine AS l WHERE l.Id = i.Id AND l.SalesOrderId = @Id AND l.LineKind = 1))
        THROW 52018, N'O linie nu este a comenzii sau nu este de articol.', 1;

    IF EXISTS (SELECT 1 FROM @Ids AS i JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = i.Id WHERE dv.DraftQtyBase > 0 OR dv.PreparingQtyBase > 0)
        THROW 52215, N'O linie are un aviz în ciornă sau e în pregătire pe o dispoziție: validați avizul sau încheiați dispoziția înainte de a închide restul.', 1;

    UPDATE l SET ClosedQtyBase = l.QtyBase - ISNULL(dv.DeliveredQtyBase, 0), ClosedReasonId = @ReasonId, ClosedAt = SYSUTCDATETIME(), ClosedBy = @UserId
    FROM sales.SalesOrderLine AS l JOIN @Ids AS i ON i.Id = l.Id
    LEFT JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = l.Id
    WHERE l.ClosedQtyBase + ISNULL(dv.DeliveredQtyBase, 0) < l.QtyBase;

    IF NOT EXISTS (SELECT 1 FROM sales.SalesOrderLine AS l LEFT JOIN sales.fn_SalesOrderLineDelivery(@CompanyId) AS dv ON dv.SalesOrderLineId = l.Id
                   WHERE l.SalesOrderId = @Id AND l.LineKind = 1 AND l.ClosedQtyBase + ISNULL(dv.DeliveredQtyBase, 0) < l.QtyBase)
        UPDATE sales.SalesOrder SET [Status] = 4, ClosedAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    ELSE
        UPDATE sales.SalesOrder SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;

    COMMIT;
    SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesOrder WHERE Id = @Id;
END;
