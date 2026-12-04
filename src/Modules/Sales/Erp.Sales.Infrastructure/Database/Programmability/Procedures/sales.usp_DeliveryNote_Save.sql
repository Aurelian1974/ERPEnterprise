CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_Save
    @CompanyId  int,
    @Header     nvarchar(max),
    @Lines      nvarchar(max),
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Ciorna avizului (02.03, V4 3.2): antetul si liniile calculate de aplicatie (SP-13), cu loturile alese (optional; FEFO la validare). Liniile se rescriu
    -- integral; din dispozitie (AV-DL) linia si loturile pastreaza linia si alegerea dispozitiei. Avizul validat nu se mai modifica (se storneaza, 52359). Liniile din comanda sunt ale unor comenzi confirmate ale clientului (52354).
    -- Avizul intern al facturii cu livrare (IsInvoiceDelivery, V4 3.6) se scrie din factura, care il leaga apoi de ea (InvoiceId).
    -- Lipsa (52020); versiune diferita (52017). Intoarce antetul (Id, RowVersion) si liniile (LineNo, Id).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Id bigint = JSON_VALUE(@Header, '$.Id'), @PartnerId int = JSON_VALUE(@Header, '$.PartnerId'),
            @DeliveryPointId int = JSON_VALUE(@Header, '$.DeliveryPointId');

    BEGIN TRANSACTION;

    IF @Id IS NOT NULL
    BEGIN
        DECLARE @Status tinyint, @Current binary(8);
        SELECT @Status = [Status], @Current = RowVersion FROM sales.SalesDeliveryNote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 52020, N'Avizul nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Avizul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
        IF @Status <> 1
            THROW 52359, N'Avizul validat nu se mai modifică; stornați-l.', 1;
    END;

    IF EXISTS (SELECT 1 FROM OPENJSON(@Lines) WITH (SalesOrderLineId bigint) AS j
               JOIN sales.SalesOrderLine AS l ON l.Id = j.SalesOrderLineId JOIN sales.SalesOrder AS o ON o.Id = l.SalesOrderId
               WHERE o.CompanyId <> @CompanyId OR o.PartnerId <> @PartnerId OR ISNULL(o.DeliveryPointId, 0) <> ISNULL(@DeliveryPointId, ISNULL(o.DeliveryPointId, 0)))
        THROW 52354, N'Avizul cuprinde comenzi ale unui singur client și ale unui singur punct de livrare.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.SalesDeliveryNote (CompanyId, TransactionTypeId, DocDate, PartnerId, DeliveryPointId, PayerPartnerId, WarehouseId, DepotId,
            CustomerOrderRef, CurrencyCode, ExchangeRate, ShippingMethodId, CarrierPartnerId, VehicleNo, TrailerNo, DriverName, DelegateName, DelegateIdDocument,
            PackagesCount, NetWeightKg, GrossWeightKg, NetAmount, VatAmount, TotalAmount, NetAmountRon, VatAmountRon, TotalAmountRon, PrintValues, NoteToCustomer,
            DeliveryOrderId, ConsignmentWarehouseId, IsInvoiceDelivery, CreatedBy)
        SELECT @CompanyId, h.TransactionTypeId, h.DocDate, h.PartnerId, h.DeliveryPointId, h.PayerPartnerId, h.WarehouseId, h.DepotId, h.CustomerOrderRef,
            h.CurrencyCode, h.ExchangeRate, h.ShippingMethodId, h.CarrierPartnerId, h.VehicleNo, h.TrailerNo, h.DriverName, h.DelegateName, h.DelegateIdDocument,
            h.PackagesCount, ISNULL(h.NetWeightKg, 0), ISNULL(h.GrossWeightKg, 0), h.NetAmount, h.VatAmount, h.TotalAmount, h.NetAmountRon, h.VatAmountRon,
            h.TotalAmountRon, h.PrintValues, h.NoteToCustomer, h.DeliveryOrderId, h.ConsignmentWarehouseId, ISNULL(h.IsInvoiceDelivery, 0), @UserId
        FROM OPENJSON(@Header) WITH (TransactionTypeId int, DocDate date, PartnerId int, DeliveryPointId int, PayerPartnerId int, WarehouseId int, DepotId int,
            CustomerOrderRef nvarchar(50), CurrencyCode char(3), ExchangeRate decimal(19,6), ShippingMethodId int, CarrierPartnerId int, VehicleNo nvarchar(15),
            TrailerNo nvarchar(15), DriverName nvarchar(100), DelegateName nvarchar(100), DelegateIdDocument nvarchar(30), PackagesCount smallint,
            NetWeightKg decimal(19,3), GrossWeightKg decimal(19,3), NetAmount decimal(19,4), VatAmount decimal(19,4), TotalAmount decimal(19,4),
            NetAmountRon decimal(19,4), VatAmountRon decimal(19,4), TotalAmountRon decimal(19,4), PrintValues bit, NoteToCustomer nvarchar(1000),
            DeliveryOrderId bigint, ConsignmentWarehouseId int, IsInvoiceDelivery bit) AS h;
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE d SET DocDate = h.DocDate, PartnerId = h.PartnerId, DeliveryPointId = h.DeliveryPointId, PayerPartnerId = h.PayerPartnerId,
            WarehouseId = h.WarehouseId, DepotId = h.DepotId, CustomerOrderRef = h.CustomerOrderRef, CurrencyCode = h.CurrencyCode, ExchangeRate = h.ExchangeRate,
            ShippingMethodId = h.ShippingMethodId, CarrierPartnerId = h.CarrierPartnerId, VehicleNo = h.VehicleNo, TrailerNo = h.TrailerNo,
            DriverName = h.DriverName, DelegateName = h.DelegateName, DelegateIdDocument = h.DelegateIdDocument, PackagesCount = h.PackagesCount,
            NetWeightKg = ISNULL(h.NetWeightKg, 0), GrossWeightKg = ISNULL(h.GrossWeightKg, 0), NetAmount = h.NetAmount, VatAmount = h.VatAmount,
            TotalAmount = h.TotalAmount, NetAmountRon = h.NetAmountRon, VatAmountRon = h.VatAmountRon, TotalAmountRon = h.TotalAmountRon,
            PrintValues = h.PrintValues, NoteToCustomer = h.NoteToCustomer, ConsignmentWarehouseId = h.ConsignmentWarehouseId,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        FROM sales.SalesDeliveryNote AS d
        CROSS JOIN OPENJSON(@Header) WITH (DocDate date, PartnerId int, DeliveryPointId int, PayerPartnerId int, WarehouseId int, DepotId int,
            CustomerOrderRef nvarchar(50), CurrencyCode char(3), ExchangeRate decimal(19,6), ShippingMethodId int, CarrierPartnerId int, VehicleNo nvarchar(15),
            TrailerNo nvarchar(15), DriverName nvarchar(100), DelegateName nvarchar(100), DelegateIdDocument nvarchar(30), PackagesCount smallint,
            NetWeightKg decimal(19,3), GrossWeightKg decimal(19,3), NetAmount decimal(19,4), VatAmount decimal(19,4), TotalAmount decimal(19,4),
            NetAmountRon decimal(19,4), VatAmountRon decimal(19,4), TotalAmountRon decimal(19,4), PrintValues bit, NoteToCustomer nvarchar(1000),
            ConsignmentWarehouseId int) AS h
        WHERE d.Id = @Id;
        DELETE lot FROM sales.SalesDeliveryNoteLot AS lot JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = lot.LineId WHERE l.DeliveryNoteId = @Id;
        DELETE FROM sales.SalesDeliveryNoteLine WHERE DeliveryNoteId = @Id;
    END;

    INSERT INTO sales.SalesDeliveryNoteLine (DeliveryNoteId, [LineNo], SalesOrderLineId, ItemVariantId, UomId, Qty, QtyBase, ListPrice, UnitPrice, DiscountPct,
        VatRateId, VatPercent, NetAmount, VatAmount, NetAmountRon, VatAmountRon, CustomerItemCode, MinShelfLifeDays, DeliveryOrderLineId)
    SELECT @Id, j.[LineNo], j.SalesOrderLineId, j.ItemVariantId, j.UomId, j.Qty, j.QtyBase, j.ListPrice, j.UnitPrice, ISNULL(j.DiscountPct, 0), j.VatRateId,
        j.VatPercent, j.NetAmount, j.VatAmount, j.NetAmountRon, j.VatAmountRon, j.CustomerItemCode, j.MinShelfLifeDays, j.DeliveryOrderLineId
    FROM OPENJSON(@Lines) WITH ([LineNo] smallint, SalesOrderLineId bigint, ItemVariantId int, UomId int, Qty decimal(19,6), QtyBase decimal(19,6),
        ListPrice decimal(19,6), UnitPrice decimal(19,6), DiscountPct decimal(9,4), VatRateId int, VatPercent decimal(9,4), NetAmount decimal(19,4),
        VatAmount decimal(19,4), NetAmountRon decimal(19,4), VatAmountRon decimal(19,4), CustomerItemCode nvarchar(50), MinShelfLifeDays smallint,
        DeliveryOrderLineId bigint) AS j;

    INSERT INTO sales.SalesDeliveryNoteLot (LineId, LotId, SerialId, LotCode, ExpiryDate, QtyBase, DeliveryOrderPickId)
    SELECT l.Id, t.LotId, t.SerialId, t.LotCode, t.ExpiryDate, t.QtyBase, t.DeliveryOrderPickId
    FROM OPENJSON(@Lines) WITH ([LineNo] smallint, Lots nvarchar(max) AS JSON) AS j
    CROSS APPLY OPENJSON(j.Lots) WITH (LotId int, SerialId int, LotCode nvarchar(50), ExpiryDate date, QtyBase decimal(19,6), DeliveryOrderPickId bigint) AS t
    JOIN sales.SalesDeliveryNoteLine AS l ON l.DeliveryNoteId = @Id AND l.[LineNo] = j.[LineNo];

    IF EXISTS (SELECT 1 FROM sales.SalesDeliveryNoteLine AS l
               WHERE l.DeliveryNoteId = @Id AND EXISTS (SELECT 1 FROM sales.SalesDeliveryNoteLot AS t WHERE t.LineId = l.Id)
                 AND l.QtyBase <> (SELECT SUM(t.QtyBase) FROM sales.SalesDeliveryNoteLot AS t WHERE t.LineId = l.Id))
        THROW 52019, N'Loturile alese ale unei linii nu însumează cantitatea liniei.', 1;

    COMMIT;
    SELECT Id, RowVersion FROM sales.SalesDeliveryNote WHERE Id = @Id;
    SELECT [LineNo], Id FROM sales.SalesDeliveryNoteLine WHERE DeliveryNoteId = @Id;
END;
