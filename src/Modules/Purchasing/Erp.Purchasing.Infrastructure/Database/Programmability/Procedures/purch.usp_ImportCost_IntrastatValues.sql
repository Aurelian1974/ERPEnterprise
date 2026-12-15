CREATE OR ALTER PROCEDURE purch.usp_ImportCost_IntrastatValues
    @CompanyId int,
    @Month     date
AS
BEGIN
    -- Valorile Intrastat ale introducerilor din UE (02.04 A6 6, Stocuri S7 3.7): pe liniile stocabile ale NIR-urilor validate in luna, de la furnizori din alte state
    -- membre. Valoarea facturata = marfa din componentele costului (la cursul NIR-ului), altfel valoarea liniei. Valoarea statistica = valoarea facturata plus
    -- transportul (componentele 4, 5) cand termenul de livrare nu il pune in pretul vanzatorului si asigurarea (7) cand nici pe ea. Termenul si transportul vin din
    -- comanda din spatele liniei, altfel din conditiile furnizorului; natura tranzactiei din conditii; originea din factura, altfel tara furnizorului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @From date = DATEFROMPARTS(YEAR(@Month), MONTH(@Month), 1);
    DECLARE @To date = EOMONTH(@From);

    WITH Lines AS (
        SELECT l.Id AS ReceiptLineId, l.NetAmountRon, r.PartnerId, p.CountryCode AS PartnerCountry,
               (SELECT SUM(c.AmountRon) FROM purch.GoodsReceiptLineCost AS c WHERE c.ReceiptLineId = l.Id AND c.Component = 1) AS Goods,
               (SELECT SUM(c.AmountRon) FROM purch.GoodsReceiptLineCost AS c WHERE c.ReceiptLineId = l.Id AND c.Component IN (4, 5)) AS Freight,
               (SELECT SUM(c.AmountRon) FROM purch.GoodsReceiptLineCost AS c WHERE c.ReceiptLineId = l.Id AND c.Component = 7) AS Insurance,
               o.Incoterm AS OrderIncoterm, o.TransportModeCode AS OrderTransport, st.Incoterm AS TermsIncoterm, st.TransportModeCode AS TermsTransport,
               st.TransactionNatureCode, lt.OriginCountryCode
        FROM purch.GoodsReceipt AS r
        JOIN purch.GoodsReceiptLine AS l ON l.ReceiptId = r.Id AND l.AcceptedQtyBase > 0
        JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        JOIN core.Item AS it ON it.Id = v.ItemId AND it.IsStockable = 1
        JOIN core.Partner AS p ON p.Id = r.PartnerId
        JOIN core.Country AS cn ON cn.Code = p.CountryCode AND cn.IsEu = 1 AND cn.Code <> 'RO'
        LEFT JOIN purch.SupplierTerms AS st ON st.CompanyId = r.CompanyId AND st.PartnerId = r.PartnerId
        OUTER APPLY (SELECT TOP (1) x.SourceDocumentId FROM purch.GoodsReceiptLineSource AS x
                     WHERE x.LineId = l.Id AND x.SourceDocumentType = 'Purchasing.PurchaseOrder') AS os
        LEFT JOIN purch.PurchaseOrder AS o ON o.Id = os.SourceDocumentId
        OUTER APPLY (SELECT TOP (1) t.OriginCountryCode
                     FROM purch.GoodsReceiptLineSource AS x
                     JOIN purch.SupplierInvoiceLine AS il ON x.SourceDocumentType = 'Purchasing.SupplierInvoice' AND il.Id = x.SourceLineId
                     JOIN purch.SupplierInvoiceLineTrade AS t ON t.InvoiceId = il.InvoiceId AND t.LineNumber = il.LineNumber
                     WHERE x.LineId = l.Id) AS lt
        WHERE r.CompanyId = @CompanyId AND r.[Status] = 3 AND r.ReversalOfId IS NULL AND r.ReceiptDate BETWEEN @From AND @To
          AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceipt AS rv WHERE rv.ReversalOfId = r.Id AND rv.[Status] = 3)
    )
    SELECT x.ReceiptLineId, x.InvoicedValueRon,
           x.InvoicedValueRon + CASE WHEN ISNULL(dt.MainCarriagePaidBySeller, 0) = 0 THEN ISNULL(x.Freight, 0) ELSE 0 END
                              + CASE WHEN ISNULL(dt.InsurancePaidBySeller, 0) = 0 THEN ISNULL(x.Insurance, 0) ELSE 0 END AS StatisticalValueRon,
           x.Incoterm, x.TransportModeCode, x.TransactionNatureCode, x.OriginCountryCode
    FROM (SELECT ReceiptLineId, CONVERT(decimal(19,4), ISNULL(Goods, NetAmountRon)) AS InvoicedValueRon, Freight, Insurance,
                 CAST(COALESCE(OrderIncoterm, TermsIncoterm) AS varchar(3)) AS Incoterm, CAST(COALESCE(OrderTransport, TermsTransport) AS varchar(1)) AS TransportModeCode,
                 TransactionNatureCode, CAST(COALESCE(OriginCountryCode, PartnerCountry) AS varchar(2)) AS OriginCountryCode
          FROM Lines) AS x
    LEFT JOIN core.DeliveryTerm AS dt ON dt.Code = x.Incoterm
    ORDER BY x.ReceiptLineId;
END;
