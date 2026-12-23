CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_Uninvoiced
    @CompanyId int,
    @PartnerId int = NULL,
    @UpToDate  date,
    @Today     date,
    @UserId    int = 0
AS
BEGIN
    -- Avizele nefacturate (02.03, V4 3.9, ecranul v4-09; IDeliveryNoteQueries): avizele validate (inclusiv plecate si livrate), fara stornari, fara avizul
    -- intern al facturii si fara consignatie (facturata din raportul de consum), cu partea ramasa de facturat: cantitatea minus stornarile validate si
    -- legaturile INVOICE, iar valorile proportional. Alerta: 2 rosie cand avizul e dintr-o luna trecuta (termenul legal: 15 ale lunii urmatoare livrarii,
    -- Codul fiscal art. 319 alin. (16)); 1 dupa UninvoicedDeliveryAlertDays zile; altfel 0. @UserId 0 = fara filtrul de portofoliu (V5).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Impartirile (valoare x rest / cantitate): deimpartitul e adus la decimal(15,4) x decimal(16,6), ca raportul sa ajunga la functia de rotunjire
    -- cu 10 zecimale, nu cu 6 (R112, G98); o valoare care nu incape in tipul ingust (TRY_CAST da NULL) se calculeaza ca inainte, fara eroarea 8115.

    DECLARE @AlertDays smallint = ISNULL((SELECT UninvoicedDeliveryAlertDays FROM sales.SalesSettings WHERE CompanyId = @CompanyId), 5);
    DECLARE @Scope tinyint = CASE WHEN @UserId = 0 THEN 1 ELSE (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId)) END;
    DECLARE @MonthStart date = DATEFROMPARTS(YEAR(@Today), MONTH(@Today), 1);

    WITH Lines AS (
        SELECT l.DeliveryNoteId,
               l.QtyBase - ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLine AS x JOIN sales.SalesDeliveryNote AS xd ON xd.Id = x.DeliveryNoteId
                                   WHERE x.ReversalOfLineId = l.Id AND xd.[Status] = 3), 0)
                         - ISNULL((SELECT SUM(k.Qty) FROM core.DocumentLink AS k WHERE k.SourceDocumentType = N'Sales.DeliveryNote' AND k.SourceLineId = l.Id
                                   AND k.ConsumptionGroup = 'INVOICE' AND k.State = 2), 0)
                         - ISNULL((SELECT SUM(rl.UninvoicedQty) FROM sales.CustomerReturnLine AS rl WHERE rl.DeliveryNoteLineId = l.Id), 0) AS OpenQty,
               l.QtyBase, l.NetAmountRon, l.VatAmountRon
        FROM sales.SalesDeliveryNoteLine AS l
    ),
    Notes AS (
        SELECT d.Id, d.Number, d.DocDate, d.PartnerId, d.[Status], d.DeliveredAt,
               SUM(CASE WHEN x.OpenQty > 0 THEN v.NetOpen ELSE 0 END) AS NetAmountRon,
               SUM(CASE WHEN x.OpenQty > 0 THEN v.VatOpen ELSE 0 END) AS VatAmountRon,
               SUM(CASE WHEN x.OpenQty > 0 THEN 1 ELSE 0 END) AS OpenLines
        FROM sales.SalesDeliveryNote AS d
        JOIN Lines AS x ON x.DeliveryNoteId = d.Id
        CROSS APPLY (SELECT (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(ISNULL(TRY_CAST(x.NetAmountRon AS decimal(15,4)) * TRY_CAST(x.OpenQty AS decimal(16,6)) / NULLIF(x.QtyBase, 0), x.NetAmountRon * x.OpenQty / NULLIF(x.QtyBase, 0)), @AmountDecimals, @RoundingMode) AS rnd) AS NetOpen,
                            (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(ISNULL(TRY_CAST(x.VatAmountRon AS decimal(15,4)) * TRY_CAST(x.OpenQty AS decimal(16,6)) / NULLIF(x.QtyBase, 0), x.VatAmountRon * x.OpenQty / NULLIF(x.QtyBase, 0)), @AmountDecimals, @RoundingMode) AS rnd) AS VatOpen) AS v
        WHERE d.CompanyId = @CompanyId AND d.IsReversal = 0 AND d.IsInvoiceDelivery = 0 AND d.ConsignmentWarehouseId IS NULL
          AND d.[Status] IN (3, 6, 7) AND d.DocDate <= @UpToDate AND (@PartnerId IS NULL OR d.PartnerId = @PartnerId)
          AND (@Scope = 1 OR d.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today)))
        GROUP BY d.Id, d.Number, d.DocDate, d.PartnerId, d.[Status], d.DeliveredAt
    )
    SELECT n.Id AS DeliveryNoteId, n.Number, n.DocDate, n.PartnerId, p.Name AS PartnerName, n.[Status], n.DeliveredAt,
           DATEDIFF(DAY, n.DocDate, @Today) AS AgeDays, n.NetAmountRon, n.VatAmountRon, n.NetAmountRon + n.VatAmountRon AS TotalAmountRon,
           DATEADD(DAY, 14, DATEADD(MONTH, 1, DATEFROMPARTS(YEAR(n.DocDate), MONTH(n.DocDate), 1))) AS LegalDeadline,
           CAST(CASE WHEN n.DocDate < @MonthStart THEN 2 WHEN DATEDIFF(DAY, n.DocDate, @Today) > @AlertDays THEN 1 ELSE 0 END AS tinyint) AS AlertKind
    FROM Notes AS n JOIN core.Partner AS p ON p.Id = n.PartnerId
    WHERE n.OpenLines > 0
    ORDER BY n.DocDate, n.Id;
END;
