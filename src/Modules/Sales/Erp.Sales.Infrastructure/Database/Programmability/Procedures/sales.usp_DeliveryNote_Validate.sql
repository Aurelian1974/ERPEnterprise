CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_Validate
    @CompanyId  int,
    @Id         bigint,
    @Number     nvarchar(30),
    @Lots       nvarchar(max),
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Validarea avizului (02.03, V4 3.3 pasii 4 si 6), in tranzactia comenzii aplicatiei: numarul fiscal, loturile finale (cele alese in ciorna sau propuse
    -- FEFO de Stocuri, S4; liniile fara lot au un rand cu LotId gol) si starea Validat. Datele de transport cerute de modul de livrare (52355). Doar ciorna
    -- (52359). Lipsa (52020); versiune diferita (52017). Intoarce randurile de lot, cu care aplicatia scrie miscarile de stoc.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8), @ShippingMethodId int, @VehicleNo nvarchar(15), @Driver nvarchar(100), @Delegate nvarchar(100);
    SELECT @Status = [Status], @Current = RowVersion, @ShippingMethodId = ShippingMethodId, @VehicleNo = VehicleNo, @Driver = DriverName,
           @Delegate = DelegateName
    FROM sales.SalesDeliveryNote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Avizul nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Avizul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1
        THROW 52359, N'Avizul este deja validat.', 1;
    IF EXISTS (SELECT 1 FROM sales.ShippingMethod WHERE Id = @ShippingMethodId AND RequiresVehicle = 1)
       AND (NULLIF(LTRIM(@VehicleNo), N'') IS NULL OR (NULLIF(LTRIM(@Driver), N'') IS NULL AND NULLIF(LTRIM(@Delegate), N'') IS NULL))
        THROW 52355, N'Modul de livrare cere numărul vehiculului și șoferul sau delegatul.', 1;

    DELETE lot FROM sales.SalesDeliveryNoteLot AS lot JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = lot.LineId WHERE l.DeliveryNoteId = @Id;
    INSERT INTO sales.SalesDeliveryNoteLot (LineId, LotId, SerialId, LotCode, ExpiryDate, QtyBase, DeliveryOrderPickId)
    SELECT t.LineId, t.LotId, t.SerialId, t.LotCode, t.ExpiryDate, t.QtyBase, t.DeliveryOrderPickId
    FROM OPENJSON(@Lots) WITH (LineId bigint, LotId int, SerialId int, LotCode nvarchar(50), ExpiryDate date, QtyBase decimal(19,6),
        DeliveryOrderPickId bigint) AS t
    JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = t.LineId AND l.DeliveryNoteId = @Id;

    IF EXISTS (SELECT 1 FROM sales.SalesDeliveryNoteLine AS l
               WHERE l.DeliveryNoteId = @Id AND l.QtyBase <> ISNULL((SELECT SUM(t.QtyBase) FROM sales.SalesDeliveryNoteLot AS t WHERE t.LineId = l.Id), 0))
        THROW 52019, N'Loturile unei linii nu însumează cantitatea liniei.', 1;

    UPDATE sales.SalesDeliveryNote SET Number = @Number, [Status] = 3, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(),
        ModifiedBy = @UserId
    WHERE Id = @Id;

    COMMIT;
    SELECT t.Id, t.LineId, t.LotId, t.SerialId, t.QtyBase, t.DeliveryOrderPickId
    FROM sales.SalesDeliveryNoteLot AS t JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = t.LineId
    WHERE l.DeliveryNoteId = @Id ORDER BY l.[LineNo], t.Id;
END;
