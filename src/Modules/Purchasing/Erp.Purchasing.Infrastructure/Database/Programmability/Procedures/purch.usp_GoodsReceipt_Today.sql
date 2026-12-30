CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_Today
    @CompanyId    int,
    @WarehouseIds core.IdList READONLY,
    @Today        date
AS
BEGIN
    -- „Receptii de azi” (02.04 A4 4.1, a4-01; R141), numai din gestiunile utilizatorului (@WarehouseIds, A4 8). Trei seturi:
    --   1. NIR-urile in lucru (ciorna, in numarare), cele mai noi intai: o coada de lucru, deci cel mult 500 (SP-10), cu numarul lor total in Total si cate din toate sunt in
    --      numarare in CountingTotal (numarate pe tot filtrul, nu pe randurile aduse);
    --   2. cate NIR-uri au fost validate cu data receptiei @Today (ziua Romaniei, data de aplicatie: NET-29) si valoarea lor, pe monede;
    --   3. ultimele 10 NIR-uri validate sau stornate, cu procentul facturat ca in purch.usp_GoodsReceipt_List.
    -- Furnizorul e cel efectiv (SP-24): NIR-ul unui furnizor unit in altul se arata la cel pastrat. Un NIR nevalidat nu are nimic facturat: InvoicedPct = 0 in setul 1.
    -- Cifrele (SP-29): GoodsReceipt.[Status] 1 = ciorna, 2 = in numarare, 3 = validat, 4 = stornat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) r.Id, r.Number, p.Id AS PartnerId, p.Name AS PartnerName, r.WarehouseId, r.ReceiptDate, r.[Status], r.CurrencyCode, r.NetAmount, r.NetAmountRon,
           r.VatAmountRon, r.SupplierDocNo, CAST(0 AS decimal(9,4)) AS InvoicedPct, r.RowVersion, COUNT(*) OVER () AS Total,
           COUNT(CASE WHEN r.[Status] = 2 THEN 1 END) OVER () AS CountingTotal
    FROM purch.GoodsReceipt AS r
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = r.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, r.PartnerId)
    WHERE r.CompanyId = @CompanyId AND r.[Status] IN (1, 2) AND r.WarehouseId IN (SELECT w.Id FROM @WarehouseIds AS w)
    ORDER BY r.ReceiptDate DESC, r.Id DESC;

    SELECT r.CurrencyCode, COUNT(*) AS ReceiptCount, SUM(r.NetAmount) AS NetAmount
    FROM purch.GoodsReceipt AS r
    WHERE r.CompanyId = @CompanyId AND r.[Status] = 3 AND r.ReceiptDate = @Today AND r.WarehouseId IN (SELECT w.Id FROM @WarehouseIds AS w)
    GROUP BY r.CurrencyCode
    ORDER BY r.CurrencyCode;

    SELECT TOP (10) r.Id, r.Number, p.Id AS PartnerId, p.Name AS PartnerName, r.WarehouseId, r.ReceiptDate, r.[Status], r.CurrencyCode, r.NetAmount, r.NetAmountRon,
           r.VatAmountRon, r.SupplierDocNo,
           CAST(CASE WHEN x.Accepted = 0 THEN 0 WHEN x.Invoiced >= x.Accepted THEN 100 ELSE x.Invoiced * 100.0 / x.Accepted END AS decimal(9,4)) AS InvoicedPct, r.RowVersion
    FROM purch.GoodsReceipt AS r
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = r.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, r.PartnerId)
    CROSS APPLY (
        SELECT ISNULL(SUM(q.Accepted), 0) AS Accepted, ISNULL(SUM(q.Invoiced), 0) AS Invoiced
        FROM (SELECT l.AcceptedQtyBase AS Accepted, i.Qty AS Invoiced
              FROM purch.GoodsReceiptLine AS l CROSS APPLY purch.fn_ReceiptLineInvoicedQty(@CompanyId, l.Id) AS i
              WHERE l.ReceiptId = r.Id AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS rv WHERE rv.ReversalOfLineId = l.Id)) AS q) AS x
    WHERE r.CompanyId = @CompanyId AND r.[Status] IN (3, 4) AND r.WarehouseId IN (SELECT w.Id FROM @WarehouseIds AS w)
    ORDER BY r.ReceiptDate DESC, r.Id DESC;
END;
