CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_List
    @CompanyId   int,
    @Status      tinyint = NULL,
    @PartnerId   int = NULL,
    @WarehouseId int = NULL,
    @From        date = NULL,
    @To          date = NULL
AS
BEGIN
    -- Lista NIR-urilor (02.04, A4 4.2, 10): dupa stare, furnizor, gestiune si perioada datei receptiei, cu procentul facturat din cantitatea acceptata
    -- (calculat din legaturile INVOICE active, nu stare). Citita de rapoarte; ecranul „Receptii de azi” citeste purch.usp_GoodsReceipt_Today. Furnizorul e cel
    -- efectiv (SP-24): NIR-ul unui furnizor unit in altul apare la cel pastrat, iar @PartnerId cuprinde tot grupul unificat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.Number, p.Id AS PartnerId, p.Name AS PartnerName, r.WarehouseId, r.ReceiptDate, r.[Status], r.CurrencyCode, r.NetAmount, r.NetAmountRon, r.VatAmountRon,
           r.SupplierDocNo, CAST(CASE WHEN x.Accepted = 0 THEN 0 WHEN x.Invoiced >= x.Accepted THEN 100 ELSE x.Invoiced * 100.0 / x.Accepted END AS decimal(9,4)) AS InvoicedPct,
           r.RowVersion
    FROM purch.GoodsReceipt AS r
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = r.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, r.PartnerId)
    CROSS APPLY (
        SELECT ISNULL(SUM(q.Accepted), 0) AS Accepted, ISNULL(SUM(q.Invoiced), 0) AS Invoiced
        FROM (SELECT l.AcceptedQtyBase AS Accepted,
                     ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = l.Id
                               AND d.ConsumptionGroup = 'INVOICE' AND d.State = 2), 0) AS Invoiced
              FROM purch.GoodsReceiptLine AS l WHERE l.ReceiptId = r.Id) AS q) AS x
    WHERE r.CompanyId = @CompanyId AND (@Status IS NULL OR r.[Status] = @Status) AND (@PartnerId IS NULL OR r.PartnerId IN (SELECT m.PartnerId FROM core.fn_PartnerMembers(@PartnerId) AS m))
      AND (@WarehouseId IS NULL OR r.WarehouseId = @WarehouseId) AND (@From IS NULL OR r.ReceiptDate >= @From) AND (@To IS NULL OR r.ReceiptDate <= @To)
    ORDER BY r.ReceiptDate DESC, r.Id DESC;
END;
