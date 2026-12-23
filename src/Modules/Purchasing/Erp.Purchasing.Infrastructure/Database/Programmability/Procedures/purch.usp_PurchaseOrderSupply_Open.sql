CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrderSupply_Open
    @CompanyId   int,
    @Variants    core.IdList READONLY,
    @WarehouseId int = NULL
AS
BEGIN
    -- Ce e inca de primit pe comenzile trimise (02.04, A1 6 si A3 3.3: IPurchaseOrderSupply), cate un rand pe livrare cu rest, in UM de baza.
    -- Restul liniei = cantitatea de baza − primita (legaturile RECEIVE active) − inchisa manual; se repartizeaza pe livrari in ordinea datelor cerute (o
    -- primire acopera intai livrarile cele mai apropiate). Livrarea cu cantitate confirmata da un rand confirmat (IsConfirmed = 1) la data confirmata,
    -- pe cel mult cantitatea confirmata; livrarea fara confirmare da un rand neconfirmat la data ceruta. Intra comenzile „Trimisa” si „Confirmata”, cu
    -- linia si livrarea deschise; comenzile in aprobare sau netrimise nu angajeaza inca furnizorul. @Variants = variantele cerute (core.IdList); lista goala = toate variantele (apelantul nu
    -- cere niciodata „nicio varianta”).
    -- Cifrele (SP-29): PurchaseOrder.Status 3 Confirmata, 6 Trimisa; core.DocumentLink.State 2 legatura activa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @AllVariants bit = CASE WHEN EXISTS (SELECT 1 FROM @Variants) THEN 0 ELSE 1 END;

    WITH Sched AS (
        SELECT o.Id AS OrderId, o.Number, o.PartnerId, o.DeliveryWarehouseId, l.Id AS LineId, l.ItemVariantId, l.QtyBase, l.Qty AS LineQty, s.Id AS ScheduleId, s.Qty,
               s.ConfirmedQty, s.ConfirmedDate, s.RequestedDate,
               ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.SourceLineId = l.Id
                         AND d.ConsumptionGroup = 'RECEIVE' AND d.State = 2), 0)
             + ISNULL((SELECT c.ClosedQty FROM core.DocumentLineClosure AS c WHERE c.SourceDocumentType = 'Purchasing.PurchaseOrder' AND c.SourceLineId = l.Id
                         AND c.ConsumptionGroup = 'RECEIVE' AND c.ReopenedAt IS NULL), 0) AS Used,
               SUM(s.Qty * l.QtyBase / l.Qty) OVER (PARTITION BY l.Id ORDER BY s.RequestedDate, s.Seq ROWS UNBOUNDED PRECEDING) AS CumBase,
               s.Qty * l.QtyBase / l.Qty AS SchedBase
        FROM purch.PurchaseOrder AS o
        JOIN purch.PurchaseOrderLine AS l ON l.OrderId = o.Id
        JOIN purch.PurchaseOrderSchedule AS s ON s.LineId = l.Id
        WHERE o.CompanyId = @CompanyId AND o.[Status] IN (3, 6) AND l.IsClosed = 0 AND s.IsOpen = 1
          AND (@WarehouseId IS NULL OR o.DeliveryWarehouseId = @WarehouseId)
          AND (@AllVariants = 1 OR EXISTS (SELECT 1 FROM @Variants AS v WHERE v.Id = l.ItemVariantId))
    ), Rest AS (
        SELECT x.*, CASE WHEN x.CumBase - x.Used <= 0 THEN 0 WHEN x.CumBase - x.Used >= x.SchedBase THEN x.SchedBase ELSE x.CumBase - x.Used END AS RestBase
        FROM Sched AS x
    )
    SELECT r.OrderId AS PurchaseOrderId, r.Number, r.PartnerId, r.ItemVariantId, r.DeliveryWarehouseId AS WarehouseId,
           CASE WHEN r.ConfirmedQty IS NULL THEN r.RestBase ELSE CASE WHEN r.RestBase < r.ConfirmedQty * r.QtyBase / r.LineQty THEN r.RestBase
                                                                      ELSE r.ConfirmedQty * r.QtyBase / r.LineQty END END AS OpenQtyBase,
           ISNULL(r.ConfirmedDate, r.RequestedDate) AS ExpectedDate, CAST(CASE WHEN r.ConfirmedQty IS NULL THEN 0 ELSE 1 END AS bit) AS IsConfirmed
    FROM Rest AS r
    WHERE r.RestBase > 0 AND (r.ConfirmedQty IS NULL OR r.ConfirmedQty > 0)
    ORDER BY ExpectedDate, r.OrderId, r.ItemVariantId;
END;
