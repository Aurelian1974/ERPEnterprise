CREATE OR ALTER PROCEDURE sales.usp_Fact_Write
    @CompanyId int,
    @InvoiceId bigint
AS
BEGIN
    -- Faptul de vanzare (02.03, V7 3.2, regulile 1, 2 si 4), in tranzactia validarii facturii sau a notei de credit: un rand pe linie, in lei, cu costul
    -- liniei (iesirea din stoc; returul pe nota din retur; altfel zero) si cu agentul, canalul, zona si grupa clientului copiate acum (agentul facturii,
    -- canalul comenzii, altfel conditiile clientului). A doua scriere pentru aceeasi factura e refuzata (52800).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);

    IF EXISTS (SELECT 1 FROM sales.SalesFactLine WITH (UPDLOCK, HOLDLOCK) WHERE InvoiceId = @InvoiceId)
        THROW 52800, N'Faptul de vânzare al facturii a fost deja scris.', 1;

    INSERT INTO sales.SalesFactLine (CompanyId, InvoiceId, InvoiceLineId, IsReversal, CreditKind, DocDate, TaxPointDate, PeriodMonth, PartnerId, PayerPartnerId,
        DeliveryPointId, CustomerGroupId, SalesChannelId, SalesZoneId, AgentId, ItemVariantId, ItemId, ItemGroupId, WarehouseId, QtyBase, ListAmountRon,
        DiscountAmountRon, NetAmountRon, CostAmountRon, ProvisionalCostRon, CostSource)
    SELECT i.CompanyId, i.Id, l.Id, i.IsReversal, i.CreditKind, i.DocDate, i.TaxPointDate, DATEFROMPARTS(YEAR(i.DocDate), MONTH(i.DocDate), 1), i.PartnerId,
           i.PayerPartnerId, ISNULL(l.DeliveryPointId, i.DeliveryPointId), t.CustomerGroupId, ISNULL(o.SalesChannelId, t.SalesChannelId), t.SalesZoneId,
           ISNULL(i.SalesAgentId, t.SalesAgentId), l.ItemVariantId, v.ItemId, it.ItemGroupId, ISNULL(i.WarehouseId, dn.WarehouseId), l.QtyBase,
           x.ListRon, x.ListRon - l.NetAmountRon, l.NetAmountRon, ISNULL(l.CostAmountRon, 0), ISNULL(l.CostAmountRon, 0),
           CASE WHEN ISNULL(l.CostAmountRon, 0) = 0 THEN 4 WHEN i.IsReversal = 1 AND i.CreditKind = 3 THEN 2 ELSE 1 END
    FROM sales.SalesInvoice AS i
    JOIN sales.SalesInvoiceLine AS l ON l.InvoiceId = i.Id
    LEFT JOIN sales.CustomerTerms AS t ON t.CompanyId = i.CompanyId AND t.PartnerId = i.PartnerId
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN core.Item AS it ON it.Id = v.ItemId
    LEFT JOIN sales.SalesDeliveryNoteLine AS dl ON dl.Id = l.DeliveryNoteLineId
    LEFT JOIN sales.SalesDeliveryNote AS dn ON dn.Id = dl.DeliveryNoteId
    LEFT JOIN sales.SalesOrderLine AS ol ON ol.Id = ISNULL(l.SalesOrderLineId, dl.SalesOrderLineId)
    LEFT JOIN sales.SalesOrder AS o ON o.Id = ol.SalesOrderId
    CROSS APPLY (SELECT CASE WHEN l.ListPrice IS NULL THEN l.NetAmountRon ELSE CONVERT(decimal(19,4), (SELECT CASE WHEN l.Qty < 0 THEN -rnd.Amount ELSE rnd.Amount END FROM core.fn_RoundAmount(CAST(ABS(l.Qty) AS decimal(15,6)) * CAST(l.ListPrice AS decimal(15,6)) * CAST(i.ExchangeRate AS decimal(13,8)), @AmountDecimals, @RoundingMode) AS rnd)) END AS ListRon) AS x
    WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId;
END;
GO
