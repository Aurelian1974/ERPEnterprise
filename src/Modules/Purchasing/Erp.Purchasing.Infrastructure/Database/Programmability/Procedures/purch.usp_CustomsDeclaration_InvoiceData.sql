CREATE OR ALTER PROCEDURE purch.usp_CustomsDeclaration_InvoiceData
    @CompanyId int,
    @InvoiceId bigint
AS
BEGIN
    -- Factura de import pentru DVI (02.04 A6 4.2 pasul 1): antetul cu tipul TVA al liniilor de marfa si tara de expediere, apoi liniile de marfa cu datele de
    -- comert exterior (codul NC si originea propuse la A6.2) si cota TVA a liniei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id AS InvoiceId, i.PartnerId, i.CurrencyCode, i.ExchangeRate, i.[Status],
           ISNULL((SELECT TOP (1) l.VatOperationType FROM purch.SupplierInvoiceLine AS l WHERE l.InvoiceId = i.Id AND l.LineKind = 1 ORDER BY l.LineNumber), '') AS VatOperationType,
           t.DispatchCountryCode
    FROM purch.SupplierInvoice AS i
    LEFT JOIN purch.SupplierInvoiceTrade AS t ON t.InvoiceId = i.Id
    WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId;

    SELECT l.Id AS InvoiceLineId, l.ItemVariantId, CAST(lt.CnCode AS varchar(10)) AS CnCode, lt.OriginCountryCode, l.NetAmount, l.NetAmountRon, l.QtyBase,
           lt.NetMassKg, lt.SupplementaryQty, CAST(r.[Percent] AS decimal(9,4)) AS VatPercent
    FROM purch.SupplierInvoiceLine AS l
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId AND i.CompanyId = @CompanyId
    JOIN core.VatRate AS r ON r.Id = l.VatRateId
    LEFT JOIN purch.SupplierInvoiceLineTrade AS lt ON lt.InvoiceId = l.InvoiceId AND lt.LineNumber = l.LineNumber AND lt.ItemVariantId = l.ItemVariantId
    WHERE l.InvoiceId = @InvoiceId AND l.LineKind = 1
    ORDER BY l.LineNumber;
END;
