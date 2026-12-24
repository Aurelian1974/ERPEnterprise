CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_PartnerData
    @CompanyId int,
    @PartnerId int
AS
BEGIN
    -- Datele furnizorului pentru factura (02.04, A5 3.2, 4.7): tara si atributele fiscale (TVA, TVA la incasare, inactiv ANAF) din Nucleu, blocarea cu motivul ei si termenul de plata
    -- din conditiile lui in firma. Fara rand: furnizorul nu exista.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT p.Id AS PartnerId, p.CountryCode, ISNULL(c.IsEu, 0) AS IsEu, p.VatPayer, p.VatOnCollection, p.AnafInactive, p.IsActive, p.IsSupplier,
           ISNULL(t.IsBlocked, 0) AS IsBlocked, t.BlockReason, t.PaymentTermDays, t.CurrencyCode AS TermsCurrencyCode
    FROM core.Partner AS p
    LEFT JOIN core.Country AS c ON c.Code = p.CountryCode
    LEFT JOIN purch.SupplierTerms AS t ON t.PartnerId = p.Id AND t.CompanyId = @CompanyId
    WHERE p.Id = @PartnerId;
END;
