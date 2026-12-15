CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoiceTrade_Get
    @CompanyId int,
    @InvoiceId bigint
AS
BEGIN
    -- Datele de comert exterior ale facturii (02.04 A6 4.1, 4.1.1), cu verificarea VIES folosita, si liniile de marfa ale facturii cu datele lor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id AS InvoiceId, p.CountryCode AS PartnerCountryCode, c.IsEu AS PartnerIsEu, i.DocumentDate, t.Incoterm, t.IncotermPlace, t.TransportModeCode,
           t.TransactionNatureCode, t.ContainerOrVehicleNo, t.DispatchCountryCode, t.SupplyDate, t.VatExigibilityDate, t.ReverseChargeReason,
           v.Id AS ViesId, v.PartnerId AS ViesPartnerId, v.CountryCode AS ViesCountryCode, v.VatNumber AS ViesVatNumber, v.RequestDate AS ViesRequestDate,
           v.IsValid AS ViesIsValid, v.TraderName AS ViesTraderName, v.TraderAddress AS ViesTraderAddress, v.ConsultationNumber AS ViesConsultationNumber,
           v.ErrorMessage AS ViesErrorMessage, v.CheckedAt AS ViesCheckedAt
    FROM purch.SupplierInvoice AS i
    JOIN core.Partner AS p ON p.Id = i.PartnerId
    JOIN core.Country AS c ON c.Code = p.CountryCode
    JOIN purch.SupplierInvoiceTrade AS t ON t.InvoiceId = i.Id
    LEFT JOIN purch.ViesCheck AS v ON v.Id = t.ViesCheckId
    WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId;

    SELECT l.Id AS LineId, l.LineNumber, l.ItemVariantId, l.VatOperationType, lt.OriginCountryCode, lt.CnCode, lt.NetMassKg, lt.SupplementaryQty
    FROM purch.SupplierInvoiceLine AS l
    JOIN purch.SupplierInvoice AS i ON i.Id = l.InvoiceId AND i.CompanyId = @CompanyId
    LEFT JOIN purch.SupplierInvoiceLineTrade AS lt ON lt.InvoiceId = l.InvoiceId AND lt.LineNumber = l.LineNumber AND lt.ItemVariantId = l.ItemVariantId
    WHERE l.InvoiceId = @InvoiceId
    ORDER BY l.LineNumber;
END;
