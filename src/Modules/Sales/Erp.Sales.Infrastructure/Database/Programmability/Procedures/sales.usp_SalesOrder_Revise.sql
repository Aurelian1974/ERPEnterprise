CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_Revise
    @CompanyId  int,
    @Id         bigint,
    @Reason     nvarchar(500),
    @Header     nvarchar(max),
    @Lines      nvarchar(max),
    @Today      date,
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Revizia comenzii confirmate (V3 3.7, 4.7): doar din Confirmata (52201); clientul, moneda si gestiunea raman (52214). Instantaneul versiunii inlocuite
    -- intra in SalesDocumentRevision (DocumentType 2), apoi continutul nou si Revision + 1; starea ramane Confirmata. Fara motiv: 52223. Lipsa (52020);
    -- versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);

    IF NULLIF(LTRIM(RTRIM(@Reason)), N'') IS NULL
        THROW 52223, N'Revizia cere un motiv.', 1;

    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8), @Revision smallint, @NetBefore decimal(19,4), @Partner int, @Currency char(3), @Warehouse int;
    SELECT @Status = [Status], @Current = RowVersion, @Revision = Revision, @NetBefore = NetAmountRon, @Partner = PartnerId, @Currency = CurrencyCode,
           @Warehouse = WarehouseId
    FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Comanda nu există în firmă.', 1;
    IF @RowVersion IS NOT NULL AND @Current <> @RowVersion
        THROW 52017, N'Comanda a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 3
        THROW 52201, N'Se revizuiește doar o comandă confirmată.', 1;
    IF JSON_VALUE(@Header, '$.PartnerId') <> @Partner OR JSON_VALUE(@Header, '$.CurrencyCode') <> @Currency OR JSON_VALUE(@Header, '$.WarehouseId') <> @Warehouse
        THROW 52214, N'Clientul, moneda și gestiunea comenzii nu se schimbă prin revizie.', 1;

    DECLARE @Snapshot nvarchar(max) = (
        SELECT o.Number, o.Revision, o.DocDate, o.PartnerId, o.DeliveryPointId, o.SalesAgentId, o.CustomerOrderRef, o.CustomerOrderDate, o.CurrencyCode,
               o.ExchangeRate, o.PriceListId, o.PriceDate, o.PaymentTermDays, o.PaymentMethodId, o.ShippingMethodId, o.Incoterm, o.IncotermPlace, o.WarehouseId,
               o.RequestedDate, o.AllowPartialDelivery, o.ReservationPriority, o.AdvancePct, o.AdvanceAmount, o.CreditHold, o.AdvanceHold, o.[Status],
               o.ListAmount, o.DiscountAmount, o.NetAmount, o.VatAmount, o.TotalAmount, o.NetAmountRon, o.TotalAmountRon, o.NoteToCustomer, o.NoteToWarehouse,
               (SELECT l.Id, l.[LineNo], l.LineKind, l.ItemVariantId, l.UomId, l.Qty, l.QtyBase, l.[Description], l.ListPrice, l.UnitPrice, l.ManualDiscountPct,
                       l.IsPriceOverridden, l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount, l.WarehouseId, l.QuoteLineId, l.ClosedQtyBase,
                       (SELECT s.Seq, s.RequestedDate, s.Qty, s.QtyBase, s.PromisedDate, s.IsPromiseManual FROM sales.SalesOrderSchedule AS s
                        WHERE s.LineId = l.Id ORDER BY s.Seq FOR JSON PATH) AS Schedules
                FROM sales.SalesOrderLine AS l WHERE l.SalesOrderId = o.Id ORDER BY l.[LineNo] FOR JSON PATH) AS Lines
        FROM sales.SalesOrder AS o WHERE o.Id = @Id
        FOR JSON PATH, WITHOUT_ARRAY_WRAPPER, INCLUDE_NULL_VALUES);

    EXEC sales.usp_SalesOrder_ApplyVersion @Id = @Id, @Header = @Header, @Lines = @Lines, @UserId = @UserId;

    DECLARE @NetAfter decimal(19,4) = (SELECT NetAmountRon FROM sales.SalesOrder WHERE Id = @Id);
    INSERT INTO sales.SalesDocumentRevision (CompanyId, DocumentType, DocumentId, Revision, ChangedBy, Reason, SnapshotJson, NetAmountRonBefore, NetAmountRonAfter)
    VALUES (@CompanyId, 2, @Id, @Revision + 1, @UserId, LTRIM(RTRIM(@Reason)), @Snapshot, @NetBefore, @NetAfter);

    -- Avansul ramane procentul comenzii; suma lui urmeaza totalul nou.
    UPDATE sales.SalesOrder SET Revision = @Revision + 1, AdvanceAmount = (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(TotalAmount * AdvancePct / 100, @AmountDecimals, @RoundingMode) AS rnd)
    WHERE Id = @Id;
    COMMIT;
    SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesOrder WHERE Id = @Id;
END;
