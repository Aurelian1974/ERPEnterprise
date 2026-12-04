CREATE OR ALTER PROCEDURE sales.usp_DeliveryOrder_Save
    @CompanyId  int,
    @Header     nvarchar(max),
    @Lines      nvarchar(max) = NULL,
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Dispozitia de livrare (02.03, V4 3.1): antetul si liniile calculate de aplicatie (SP-13). Liniile se rescriu doar in ciorna (52351); fara @Lines se
    -- schimba doar datele de lucru (pregatitorul, data, coletele, paletii, masa, volumul, nota), in orice stare deschisa. O singura gestiune (52350): cea a
    -- fiecarei linii de comanda. Lipsa (52020); versiune diferita (52017). Intoarce antetul (Id, RowVersion) si liniile (LineNo, Id).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Id bigint = JSON_VALUE(@Header, '$.Id'), @WarehouseId int = JSON_VALUE(@Header, '$.WarehouseId');

    BEGIN TRANSACTION;

    IF @Id IS NOT NULL
    BEGIN
        DECLARE @Status tinyint, @Current binary(8);
        SELECT @Status = [Status], @Current = RowVersion FROM sales.DeliveryOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 52020, N'Dispoziția de livrare nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Dispoziția a fost schimbată de alt utilizator; reîncărcați datele.', 1;
        IF @Status IN (4, 9) OR (@Lines IS NOT NULL AND @Status <> 1)
            THROW 52351, N'Liniile unei dispoziții lansate nu se schimbă (retrageți-o în ciornă), iar cea închisă sau anulată nu se mai modifică.', 1;
    END;

    IF @Lines IS NOT NULL AND EXISTS (
        SELECT 1 FROM OPENJSON(@Lines) WITH (SalesOrderLineId bigint) AS j
        LEFT JOIN sales.SalesOrderLine AS l ON l.Id = j.SalesOrderLineId
        LEFT JOIN sales.SalesOrder AS o ON o.Id = l.SalesOrderId AND o.CompanyId = @CompanyId
        WHERE o.Id IS NULL OR ISNULL(l.WarehouseId, o.WarehouseId) <> @WarehouseId)
        THROW 52350, N'Dispoziția ia linii dintr-o singură gestiune.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.DeliveryOrder (CompanyId, TransactionTypeId, Number, DocDate, WarehouseId, DepotId, PlannedDate, DeliveryPlanId, AssignedToUserId,
            Priority, PackagesCount, PalletsCount, GrossWeightKg, VolumeM3, NoteToWarehouse, CreatedBy)
        SELECT @CompanyId, h.TransactionTypeId, h.Number, h.DocDate, h.WarehouseId, h.DepotId, h.PlannedDate, h.DeliveryPlanId, h.AssignedToUserId,
            ISNULL(h.Priority, 5), h.PackagesCount, h.PalletsCount, ISNULL(h.GrossWeightKg, 0), h.VolumeM3, h.NoteToWarehouse, @UserId
        FROM OPENJSON(@Header) WITH (TransactionTypeId int, Number nvarchar(30), DocDate date, WarehouseId int, DepotId int, PlannedDate date,
            DeliveryPlanId bigint, AssignedToUserId int, Priority tinyint, PackagesCount smallint, PalletsCount smallint, GrossWeightKg decimal(19,3),
            VolumeM3 decimal(19,3), NoteToWarehouse nvarchar(1000)) AS h;
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE o SET PlannedDate = h.PlannedDate, AssignedToUserId = h.AssignedToUserId, Priority = ISNULL(h.Priority, o.Priority),
            PackagesCount = h.PackagesCount, PalletsCount = h.PalletsCount, GrossWeightKg = ISNULL(h.GrossWeightKg, o.GrossWeightKg), VolumeM3 = h.VolumeM3,
            NoteToWarehouse = h.NoteToWarehouse, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        FROM sales.DeliveryOrder AS o
        CROSS JOIN OPENJSON(@Header) WITH (PlannedDate date, AssignedToUserId int, Priority tinyint, PackagesCount smallint, PalletsCount smallint,
            GrossWeightKg decimal(19,3), VolumeM3 decimal(19,3), NoteToWarehouse nvarchar(1000)) AS h
        WHERE o.Id = @Id;
        IF @Lines IS NOT NULL
            DELETE FROM sales.DeliveryOrderLine WHERE DeliveryOrderId = @Id;
    END;

    IF @Lines IS NOT NULL
        INSERT INTO sales.DeliveryOrderLine (DeliveryOrderId, [LineNo], SalesOrderLineId, PartnerId, DeliveryPointId, ItemVariantId, QtyRequested,
            MinShelfLifeDays, GrossWeightKg)
        SELECT @Id, j.[LineNo], j.SalesOrderLineId, j.PartnerId, j.DeliveryPointId, j.ItemVariantId, j.QtyRequested, j.MinShelfLifeDays,
            ISNULL(j.GrossWeightKg, 0)
        FROM OPENJSON(@Lines) WITH ([LineNo] smallint, SalesOrderLineId bigint, PartnerId int, DeliveryPointId int, ItemVariantId int,
            QtyRequested decimal(19,6), MinShelfLifeDays smallint, GrossWeightKg decimal(19,3)) AS j;

    COMMIT;
    SELECT Id, RowVersion FROM sales.DeliveryOrder WHERE Id = @Id;
    SELECT [LineNo], Id FROM sales.DeliveryOrderLine WHERE DeliveryOrderId = @Id;
END;
