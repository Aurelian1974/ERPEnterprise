CREATE OR ALTER PROCEDURE sales.usp_Document_FindByNumber
    @CompanyId int,
    @DocType   varchar(40),
    @Number    nvarchar(30)
AS
BEGIN
    -- Cautarea documentului dupa numar pentru drumul documentului (02.03, V7 3.6): primele 20 de documente ale firmei de tipul dat al caror numar incepe cu
    -- textul dat (cautare prefix pe numar), cele mai noi intai. Factura si nota de credit stau in sales.SalesInvoice (IsReversal).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Prefix nvarchar(100) = REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(@Number)), N'[', N'[[]'), N'%', N'[%]'), N'_', N'[_]') + N'%';

    SELECT TOP (20) x.DocId, x.Number, x.DocDate, x.PartnerName
    FROM (
        SELECT q.Id AS DocId, q.Number, q.DocDate, p.Name AS PartnerName
        FROM sales.SalesQuote AS q JOIN core.Partner AS p ON p.Id = q.PartnerId
        WHERE @DocType = 'Sales.Quote' AND q.CompanyId = @CompanyId AND q.Number LIKE @Prefix
        UNION ALL
        SELECT o.Id, o.Number, o.DocDate, p.Name
        FROM sales.SalesOrder AS o JOIN core.Partner AS p ON p.Id = o.PartnerId
        WHERE @DocType = 'Sales.Order' AND o.CompanyId = @CompanyId AND o.Number LIKE @Prefix
        UNION ALL
        SELECT f.Id, f.Number, f.DocDate, p.Name
        FROM sales.SalesProforma AS f JOIN core.Partner AS p ON p.Id = f.PartnerId
        WHERE @DocType = 'Sales.Proforma' AND f.CompanyId = @CompanyId AND f.Number LIKE @Prefix
        UNION ALL
        SELECT d.Id, d.Number, d.DocDate, NULL
        FROM sales.DeliveryOrder AS d
        WHERE @DocType = 'Sales.DeliveryOrder' AND d.CompanyId = @CompanyId AND d.Number LIKE @Prefix
        UNION ALL
        SELECT n.Id, n.Number, n.DocDate, p.Name
        FROM sales.SalesDeliveryNote AS n JOIN core.Partner AS p ON p.Id = n.PartnerId
        WHERE @DocType = 'Sales.DeliveryNote' AND n.CompanyId = @CompanyId AND n.Number LIKE @Prefix
        UNION ALL
        SELECT i.Id, i.Number, i.DocDate, p.Name
        FROM sales.SalesInvoice AS i JOIN core.Partner AS p ON p.Id = i.PartnerId
        WHERE @DocType IN ('Sales.Invoice', 'Sales.CreditNote') AND i.CompanyId = @CompanyId AND i.Number LIKE @Prefix
          AND i.IsReversal = CASE WHEN @DocType = 'Sales.CreditNote' THEN 1 ELSE 0 END
        UNION ALL
        SELECT r.Id, r.Number, r.DocDate, p.Name
        FROM sales.CustomerReturn AS r JOIN core.Partner AS p ON p.Id = r.PartnerId
        WHERE @DocType = 'Sales.CustomerReturn' AND r.CompanyId = @CompanyId AND r.Number LIKE @Prefix
    ) AS x
    ORDER BY x.DocDate DESC, x.DocId DESC;
END;
