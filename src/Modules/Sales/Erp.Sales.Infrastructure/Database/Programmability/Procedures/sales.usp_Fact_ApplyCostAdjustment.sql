CREATE OR ALTER PROCEDURE sales.usp_Fact_ApplyCostAdjustment
    @CompanyId      int,
    @EventId        uniqueidentifier,
    @AdjustmentKind tinyint,
    @AccountingDate date,
    @Lines          nvarchar(max)
AS
BEGIN
    -- Corectia de cost a vanzarilor (02.03, V7 regula 3), din CostStocAjustat: suma fiecarei miscari de iesire se imparte pe randurile de vanzare ale liniei
    -- de aviz, dupa cantitatea facturata. Randul provizoriu isi schimba costul; randul definitiv primeste un rand de ajustare in luna corectiei. Acelasi
    -- eveniment nu se aplica de doua ori. Intoarce numarul randurilor atinse.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    IF EXISTS (SELECT 1 FROM sales.SalesFactCostChange WITH (UPDLOCK, HOLDLOCK) WHERE EventId = @EventId)
    BEGIN
        COMMIT;
        SELECT 0 AS Touched;
        RETURN;
    END;

    DECLARE @Share TABLE (FactLineId bigint NOT NULL PRIMARY KEY, IsFinal bit NOT NULL, AmountRon decimal(19,4) NOT NULL);
    INSERT INTO @Share (FactLineId, IsFinal, AmountRon)
    SELECT f.Id, f.IsFinal, SUM(CONVERT(decimal(19,4), ROUND(m.Amount * f.QtyBase / dl.QtyBase, 4)))
    FROM OPENJSON(@Lines) WITH (MovementId bigint, Amount decimal(19,4)) AS m
    JOIN sales.SalesDeliveryNoteLot AS lot ON lot.StockMovementId = m.MovementId
    JOIN sales.SalesDeliveryNoteLine AS dl ON dl.Id = lot.LineId AND dl.QtyBase > 0
    JOIN sales.SalesInvoiceLine AS il ON il.DeliveryNoteLineId = dl.Id
    JOIN sales.SalesFactLine AS f WITH (UPDLOCK) ON f.InvoiceLineId = il.Id AND f.AdjustmentOfLineId IS NULL AND f.CompanyId = @CompanyId AND f.IsReversal = 0
    WHERE m.MovementId IS NOT NULL AND m.Amount <> 0
    GROUP BY f.Id, f.IsFinal
    HAVING SUM(CONVERT(decimal(19,4), ROUND(m.Amount * f.QtyBase / dl.QtyBase, 4))) <> 0;

    UPDATE f SET CostAmountRon = f.CostAmountRon + s.AmountRon, CostSource = 1
    FROM sales.SalesFactLine AS f JOIN @Share AS s ON s.FactLineId = f.Id
    WHERE s.IsFinal = 0;

    INSERT INTO sales.SalesFactCostChange (FactLineId, EventId, AdjustmentKind, AmountRon, AccountingDate)
    SELECT s.FactLineId, @EventId, @AdjustmentKind, s.AmountRon, @AccountingDate FROM @Share AS s WHERE s.IsFinal = 0;

    DECLARE @New TABLE (Id bigint NOT NULL, AmountRon decimal(19,4) NOT NULL);
    INSERT INTO sales.SalesFactLine (CompanyId, InvoiceId, InvoiceLineId, AdjustmentOfLineId, IsReversal, CreditKind, DocDate, TaxPointDate, PeriodMonth, PartnerId,
        PayerPartnerId, DeliveryPointId, CustomerGroupId, SalesChannelId, SalesZoneId, AgentId, ItemVariantId, ItemId, ItemGroupId, WarehouseId, QtyBase,
        ListAmountRon, DiscountAmountRon, NetAmountRon, CostAmountRon, ProvisionalCostRon, CostSource)
    OUTPUT inserted.Id, inserted.CostAmountRon INTO @New (Id, AmountRon)
    SELECT f.CompanyId, f.InvoiceId, f.InvoiceLineId, f.Id, f.IsReversal, f.CreditKind, @AccountingDate, NULL,
           DATEFROMPARTS(YEAR(@AccountingDate), MONTH(@AccountingDate), 1), f.PartnerId, f.PayerPartnerId, f.DeliveryPointId, f.CustomerGroupId, f.SalesChannelId,
           f.SalesZoneId, f.AgentId, f.ItemVariantId, f.ItemId, f.ItemGroupId, f.WarehouseId, 0, 0, 0, 0, s.AmountRon, 0, 1
    FROM sales.SalesFactLine AS f JOIN @Share AS s ON s.FactLineId = f.Id
    WHERE s.IsFinal = 1;

    INSERT INTO sales.SalesFactCostChange (FactLineId, EventId, AdjustmentKind, AmountRon, AccountingDate)
    SELECT n.Id, @EventId, @AdjustmentKind, n.AmountRon, @AccountingDate FROM @New AS n;

    COMMIT;
    SELECT COUNT(*) AS Touched FROM @Share;
END;
GO
