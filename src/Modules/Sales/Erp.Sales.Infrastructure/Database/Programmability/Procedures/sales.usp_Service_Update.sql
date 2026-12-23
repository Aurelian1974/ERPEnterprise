CREATE OR ALTER PROCEDURE sales.usp_Service_Update
    @CompanyId int,
    @From      date,
    @To        date
AS
BEGIN
    -- Nivelul de servire (02.03, V7 3.5, regula 6): recalculeaza randurile liniilor de comanda confirmate sau inchise cu data promisa in interval. Data
    -- promisa e cea mai tarzie din graficul liniei (altfel data ceruta). Livrat = avizele validate minus stornarile lor. „Completa” cu toleranta
    -- ServiceCompleteTolerancePct; „la timp” daca ultima livrare a liniei complete e pana la data promisa plus ServiceOnTimeLateDays. Cantitatea inchisa
    -- nelivrata e vanzare pierduta, cu motivul inchiderii, la pretul net al liniei in lei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Impartirile (valoare x rest / cantitate): deimpartitul e adus la decimal(15,4) x decimal(16,6), ca raportul sa ajunga la functia de rotunjire
    -- cu 10 zecimale, nu cu 6 (R112, G98); o valoare care nu incape in tipul ingust (TRY_CAST da NULL) se calculeaza ca inainte, fara eroarea 8115.
    -- Raportul e adus la decimal(27,10) inaintea inmultirii cu cursul (decimal(18,8)): produsul ajunge la functie cu 10 zecimale.

    DECLARE @Tolerance decimal(9,4) = 0, @Late int = 0;
    SELECT @Tolerance = ServiceCompleteTolerancePct, @Late = ServiceOnTimeLateDays FROM sales.SalesSettings WHERE CompanyId = @CompanyId;

    DECLARE @Rows TABLE (OrderLineId bigint NOT NULL PRIMARY KEY, SalesOrderId bigint NOT NULL, PartnerId int NOT NULL, AgentId int NULL, ItemVariantId int NOT NULL,
        WarehouseId int NULL, RequestedDate date NULL, PromisedDate date NOT NULL, ConfirmedQty decimal(19,6) NOT NULL, DeliveredQty decimal(19,6) NOT NULL,
        LastDeliveryDate date NULL, LostQty decimal(19,6) NOT NULL, LostReasonId int NULL, LostAmountRon decimal(19,4) NOT NULL);

    INSERT INTO @Rows
    SELECT l.Id, o.Id, o.PartnerId, o.SalesAgentId, l.ItemVariantId, ISNULL(l.WarehouseId, o.WarehouseId), s.RequestedDate, s.PromisedDate, l.QtyBase,
           ISNULL(d.Delivered, 0), d.LastDate, l.ClosedQtyBase, CASE WHEN l.ClosedQtyBase > 0 THEN l.ClosedReasonId END,
           CONVERT(decimal(19,4), (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(ISNULL(TRY_CAST(TRY_CAST(l.NetAmount AS decimal(15,4)) * TRY_CAST(l.ClosedQtyBase AS decimal(16,6)) / l.QtyBase AS decimal(27,10)) * TRY_CAST(o.ExchangeRate AS decimal(18,8)), l.ClosedQtyBase * l.NetAmount / l.QtyBase * o.ExchangeRate), @AmountDecimals, @RoundingMode) AS rnd))
    FROM sales.SalesOrder AS o
    JOIN sales.SalesOrderLine AS l ON l.SalesOrderId = o.Id AND l.ItemVariantId IS NOT NULL AND l.QtyBase > 0
    CROSS APPLY (SELECT MAX(x.RequestedDate) AS RequestedDate, ISNULL(MAX(x.PromisedDate), ISNULL(MAX(x.RequestedDate), ISNULL(o.RequestedDate, o.DocDate))) AS PromisedDate
                 FROM (SELECT sc.RequestedDate, sc.PromisedDate FROM sales.SalesOrderSchedule AS sc WHERE sc.LineId = l.Id
                       UNION ALL SELECT NULL, NULL) AS x) AS s
    OUTER APPLY (SELECT SUM(CASE WHEN n.IsReversal = 1 THEN -dl.QtyBase ELSE dl.QtyBase END) AS Delivered,
                        MAX(CASE WHEN n.IsReversal = 0 THEN n.DocDate END) AS LastDate
                 FROM sales.SalesDeliveryNoteLine AS dl JOIN sales.SalesDeliveryNote AS n ON n.Id = dl.DeliveryNoteId
                 WHERE dl.SalesOrderLineId = l.Id AND n.[Status] IN (3, 4, 6, 7)) AS d
    WHERE o.CompanyId = @CompanyId AND o.[Status] IN (3, 4) AND s.PromisedDate BETWEEN @From AND @To;

    DELETE s FROM sales.OrderLineService AS s
    WHERE s.CompanyId = @CompanyId AND s.PromisedDate BETWEEN @From AND @To AND NOT EXISTS (SELECT 1 FROM @Rows AS r WHERE r.OrderLineId = s.OrderLineId);
    DELETE s FROM sales.OrderLineService AS s JOIN @Rows AS r ON r.OrderLineId = s.OrderLineId;

    INSERT INTO sales.OrderLineService (OrderLineId, CompanyId, SalesOrderId, PartnerId, AgentId, ItemVariantId, WarehouseId, RequestedDate, PromisedDate, ConfirmedQty,
        DeliveredQty, LastDeliveryDate, IsOnTime, IsComplete, LostQty, LostReasonId, LostAmountRon)
    SELECT r.OrderLineId, @CompanyId, r.SalesOrderId, r.PartnerId, r.AgentId, r.ItemVariantId, r.WarehouseId, r.RequestedDate, r.PromisedDate, r.ConfirmedQty,
           r.DeliveredQty, r.LastDeliveryDate,
           CASE WHEN c.IsComplete = 1 AND r.LastDeliveryDate <= DATEADD(DAY, @Late, r.PromisedDate) THEN 1 ELSE 0 END, c.IsComplete, r.LostQty, r.LostReasonId,
           r.LostAmountRon
    FROM @Rows AS r
    CROSS APPLY (SELECT CAST(CASE WHEN r.DeliveredQty >= r.ConfirmedQty * (1 - @Tolerance / 100) THEN 1 ELSE 0 END AS bit) AS IsComplete) AS c;
END;
GO
