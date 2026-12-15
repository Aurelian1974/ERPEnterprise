CREATE OR ALTER PROCEDURE purch.usp_CustomsDeclaration_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- DVI-ul cu liniile si sursele lor (02.04 A6 3.1).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id, d.Number, d.TransactionTypeId, d.PartnerId, p.Name AS PartnerName, d.Mrn, d.DeclarationDate, d.CustomsOfficeCode, d.BrokerPartnerId,
           d.DispatchCountryCode, d.OriginCountryCode, d.PreferenceCode, d.ProofOfOriginType, d.ProofOfOriginNo, d.CustomsCurrencyCode, d.CustomsExchangeRate,
           d.CustomsRegime, d.VatPaymentMode, d.CustomsValueRon, d.DutyRon, d.ExciseRon, d.OtherTaxesRon, d.VatBaseRon, d.VatRon, d.[Status], d.ReversalOfId, d.Notes,
           d.RowVersion
    FROM purch.ImportCustomsDeclaration AS d JOIN core.Partner AS p ON p.Id = d.PartnerId
    WHERE d.Id = @Id AND d.CompanyId = @CompanyId;

    SELECT l.Id, l.ItemNo, l.NcCode, l.OriginCountryCode, l.PreferenceCode, l.ProofOfOriginType, l.ProofOfOriginNo, l.NetMassKg, l.SupplementaryQty,
           l.InvoiceValueCurrency, l.CustomsValueRon, l.ProposedDutyRatePct, l.ProposedDutyRon, l.ProposedAdditionalRon, l.ProposedVatRon, l.DutyRatePct, l.DutyRon,
           l.AdditionalDutyRatePct, l.AdditionalDutyRon, l.ExciseRon, l.OtherTaxesRon, l.VatBaseRon, l.VatRatePct, l.VatRon
    FROM purch.ImportCustomsDeclarationLine AS l
    JOIN purch.ImportCustomsDeclaration AS d ON d.Id = l.DeclarationId AND d.CompanyId = @CompanyId
    WHERE l.DeclarationId = @Id
    ORDER BY l.ItemNo;

    SELECT s.LineId, s.InvoiceId, s.InvoiceLineId, il.ItemVariantId, il.NetAmountRon
    FROM purch.ImportCustomsDeclarationSource AS s
    JOIN purch.SupplierInvoiceLine AS il ON il.Id = s.InvoiceLineId
    JOIN purch.ImportCustomsDeclaration AS d ON d.Id = s.DeclarationId AND d.CompanyId = @CompanyId
    WHERE s.DeclarationId = @Id;
END;
