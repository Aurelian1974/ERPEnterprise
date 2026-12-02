CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Delete
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Sterge fizic o ciorna care n-a fost numerotata niciodata (02.04, A3 3.2; SQL-20: nimic nu se sterge dupa numerotare). O comanda numerotata se
    -- anuleaza. Alta stare sau comanda numerotata: 53201; lipseste: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Number nvarchar(30);
    SELECT @Status = [Status], @Number = Number FROM purch.PurchaseOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Comanda nu există.', 1;
    IF @Status <> 1 OR @Number IS NOT NULL
        THROW 53201, N'Doar o ciornă nenumerotată se poate șterge; o comandă numerotată se anulează.', 1;

    DELETE s FROM purch.PurchaseOrderSchedule AS s JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId WHERE l.OrderId = @Id;
    DELETE FROM purch.PurchaseOrderLine WHERE OrderId = @Id;
    DELETE FROM purch.PurchaseOrder WHERE Id = @Id;
END;
