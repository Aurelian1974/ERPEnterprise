CREATE OR ALTER PROCEDURE sales.usp_DeliveryOrder_Delete
    @CompanyId  int,
    @Id         bigint,
    @RowVersion binary(8)
AS
BEGIN
    -- Stergerea dispozitiei in ciorna (02.03, V4 3.1); lansata se retrage intai (52351). Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.DeliveryOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Dispoziția de livrare nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Dispoziția a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1
        THROW 52351, N'Se șterge doar dispoziția în ciornă; cea lansată se retrage sau se anulează.', 1;
    DELETE k FROM sales.DeliveryOrderPick AS k JOIN sales.DeliveryOrderLine AS l ON l.Id = k.LineId WHERE l.DeliveryOrderId = @Id;
    DELETE FROM sales.DeliveryOrderLine WHERE DeliveryOrderId = @Id;
    DELETE FROM sales.DeliveryOrder WHERE Id = @Id;
    COMMIT;
END;
