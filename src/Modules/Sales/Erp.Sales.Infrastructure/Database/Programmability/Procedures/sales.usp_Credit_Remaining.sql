CREATE OR ALTER PROCEDURE sales.usp_Credit_Remaining
    @CompanyId    int,
    @InvoiceIds   nvarchar(max),
    @NoteLineIds  nvarchar(max) = NULL
AS
BEGIN
    -- Liniile facturilor date (@InvoiceIds: JSON cu id-uri) sau ale facturilor validate care au facturat liniile de aviz date (@NoteLineIds), cu ce s-a
    -- creditat deja pe ele (02.03, V6 3.3): cantitatea (note de storno si de retur) si valoarea, cu ciornele altor note. Sursa notelor de credit.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id AS InvoiceId, i.Number, i.DocDate, i.[Status], i.IsReversal, i.InvoiceKind, i.PartnerId, i.PayerPartnerId, i.DeliveryPointId, i.CurrencyCode,
           i.ExchangeRate, i.ExchangeRateDate, i.VatOnCollection, i.PaymentMethodId, i.SalesAgentId, i.CostCenterId, i.ProjectId, i.NetAmount AS InvoiceNetAmount,
           i.TotalAmount AS InvoiceTotalAmount, l.Id AS LineId, l.[LineNo], l.SourceKind, l.DeliveryNoteLineId, l.ItemVariantId, l.ServiceText, l.UomId, l.Qty,
           l.QtyBase, l.ListPrice, l.UnitPrice, l.DiscountPct, l.VatRateId, l.VatPercent, l.VatCategoryCode, l.VatExemptionReasonId, l.NetAmount, l.VatAmount,
           l.NetAmountRon, l.VatAmountRon, l.CustomerItemCode, l.CnCode, l.UnitCostRon, l.CostAmountRon, x.CreditedQtyBase, x.CreditedNet, x.CreditedVat
    FROM sales.SalesInvoice AS i
    JOIN sales.SalesInvoiceLine AS l ON l.InvoiceId = i.Id
    CROSS APPLY (SELECT ISNULL(-SUM(CASE WHEN c.CreditKind IN (1, 2, 3) THEN cl.QtyBase ELSE 0 END), 0) AS CreditedQtyBase,
                        ISNULL(-SUM(cl.NetAmount), 0) AS CreditedNet, ISNULL(-SUM(cl.VatAmount), 0) AS CreditedVat
                 FROM sales.SalesInvoiceLine AS cl JOIN sales.SalesInvoice AS c ON c.Id = cl.InvoiceId
                 WHERE cl.OriginalInvoiceLineId = l.Id AND c.[Status] IN (1, 3, 4)) AS x
    WHERE i.CompanyId = @CompanyId
      AND (i.Id IN (SELECT CAST([value] AS bigint) FROM OPENJSON(@InvoiceIds))
           OR (@NoteLineIds IS NOT NULL AND i.[Status] IN (3, 4) AND i.IsReversal = 0
               AND l.DeliveryNoteLineId IN (SELECT CAST([value] AS bigint) FROM OPENJSON(@NoteLineIds))))
    ORDER BY i.DocDate, i.Id, l.[LineNo];
END;
