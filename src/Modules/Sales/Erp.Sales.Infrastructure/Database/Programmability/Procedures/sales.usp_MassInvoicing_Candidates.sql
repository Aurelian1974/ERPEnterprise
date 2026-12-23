CREATE OR ALTER PROCEDURE sales.usp_MassInvoicing_Candidates
    @CompanyId   int,
    @UpTo        date,
    @WarehouseId int = NULL,
    @SalesAgentId int = NULL,
    @SalesZoneId int = NULL,
    @PartnerId   int = NULL,
    @UserId      int,
    @Today       date
AS
BEGIN
    -- Avizele de facturat in masa (02.03, V5 3.5 pasul 1): validate, plecate sau livrate, pana la data data, cu rest de facturat (cantitatea minus stornarile
    -- validate sau in ciorna si legaturile INVOICE in ciorna sau active), fara avizele interne ale facturilor cu livrare, de consignatie si stornari; filtrele
    -- pe gestiune, agentul si zona clientului, client; doar clientii vizibili utilizatorului (V1 3.8). Cu gruparea clientului (sau implicita a firmei),
    -- decadele lui, codul fiscal, emailul de facturare, confirmarea livrarii si restul cu TVA in moneda avizului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Impartirile (valoare x rest / cantitate): deimpartitul e adus la decimal(15,4) x decimal(16,6), ca raportul sa ajunga la functia de rotunjire
    -- cu 10 zecimale, nu cu 6 (R112, G98); o valoare care nu incape in tipul ingust (TRY_CAST da NULL) se calculeaza ca inainte, fara eroarea 8115.
    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    DECLARE @Grouping tinyint = (SELECT DefaultInvoiceGrouping FROM sales.SalesSettings WHERE CompanyId = @CompanyId);
    DECLARE @Pod bit = ISNULL((SELECT PodRequiredForInvoice FROM sales.SalesSettings WHERE CompanyId = @CompanyId), 0);

    WITH Open_ AS (
        SELECT l.DeliveryNoteId, l.QtyBase, l.NetAmount + l.VatAmount AS Gross, ol.SalesOrderId,
               l.QtyBase
               - ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLine AS x JOIN sales.SalesDeliveryNote AS xd ON xd.Id = x.DeliveryNoteId
                         WHERE x.ReversalOfLineId = l.Id AND xd.[Status] IN (1, 3)), 0)
               - ISNULL((SELECT SUM(k.Qty) FROM core.DocumentLink AS k
                         WHERE k.SourceDocumentType = N'Sales.DeliveryNote' AND k.SourceLineId = l.Id AND k.ConsumptionGroup = 'INVOICE' AND k.State IN (1, 2)), 0)
               - ISNULL((SELECT SUM(rl.UninvoicedQty) FROM sales.CustomerReturnLine AS rl WHERE rl.DeliveryNoteLineId = l.Id), 0)
                 AS OpenQtyBase
        FROM sales.SalesDeliveryNoteLine AS l
        JOIN sales.SalesDeliveryNote AS d ON d.Id = l.DeliveryNoteId
        LEFT JOIN sales.SalesOrderLine AS ol ON ol.Id = l.SalesOrderLineId
        WHERE d.CompanyId = @CompanyId AND d.[Status] IN (3, 6, 7) AND d.DocDate <= @UpTo AND d.IsReversal = 0 AND d.IsInvoiceDelivery = 0
          AND d.ConsignmentWarehouseId IS NULL AND (@WarehouseId IS NULL OR d.WarehouseId = @WarehouseId) AND (@PartnerId IS NULL OR d.PartnerId = @PartnerId)
    )
    SELECT d.Id AS DeliveryNoteId, d.Number, d.DocDate, d.PartnerId, p.Name AS PartnerName, d.PayerPartnerId, d.CurrencyCode,
           MIN(o.SalesOrderId) AS SalesOrderId, ISNULL(ct.InvoiceGrouping, ISNULL(@Grouping, 1)) AS Grouping, ct.InvoiceSplitDays AS SplitDays,
           p.FiscalCode, p.PartnerType, CAST(CASE WHEN d.DeliveredAt IS NULL THEN 0 ELSE 1 END AS bit) AS Delivered, @Pod AS PodRequired,
           CAST(CASE WHEN NULLIF(LTRIM(ct.InvoiceEmail), N'') IS NULL THEN 0 ELSE 1 END AS bit) AS HasInvoiceEmail,
           CAST((SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(SUM(CASE WHEN o.QtyBase = 0 THEN 0 ELSE ISNULL(TRY_CAST(o.Gross AS decimal(15,4)) * TRY_CAST(o.OpenQtyBase AS decimal(16,6)) / o.QtyBase, o.Gross * o.OpenQtyBase / o.QtyBase) END), @AmountDecimals, @RoundingMode) AS rnd) AS decimal(19,4)) AS OpenAmount
    FROM Open_ AS o
    JOIN sales.SalesDeliveryNote AS d ON d.Id = o.DeliveryNoteId
    JOIN core.Partner AS p ON p.Id = d.PartnerId
    LEFT JOIN sales.CustomerTerms AS ct ON ct.CompanyId = @CompanyId AND ct.PartnerId = d.PartnerId
    WHERE o.OpenQtyBase > 0
      AND (@SalesAgentId IS NULL OR ct.SalesAgentId = @SalesAgentId) AND (@SalesZoneId IS NULL OR ct.SalesZoneId = @SalesZoneId)
      AND (@Scope = 1 OR d.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today)))
    GROUP BY d.Id, d.Number, d.DocDate, d.PartnerId, p.Name, d.PayerPartnerId, d.CurrencyCode, ct.InvoiceGrouping, ct.InvoiceSplitDays, p.FiscalCode,
             p.PartnerType, d.DeliveredAt, ct.InvoiceEmail
    ORDER BY d.DocDate, d.Id;
END;
