CREATE OR ALTER PROCEDURE core.usp_Company_Get
    @Id int
AS
BEGIN
    -- SP-25, exceptie: administrare la nivelul instalarii sau al grupului (firme, utilizatori, plan alternativ): lucreaza peste firme prin definitie.
    -- Fisa firmei (macheta 03, tab-urile Date generale si Conturi bancare). Dreptul se verifica in aplicatie.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT c.Id, c.GroupId, c.Code, c.Name, c.FiscalCode, c.VatPayer, c.VatOnCollection, c.TradeRegisterNo, c.ShareCapital,
           c.Address, c.City, c.CitySirutaCode, c.CountyCode, c.CountryCode, c.PostalCode, c.Phone, c.Email, c.FunctionalCurrency, c.DefaultPrecisionPolicyId,
           c.IncludeInConsolidation, c.IsActive, c.ModifiedAt, COALESCE(m.DisplayName, cr.DisplayName) AS ModifiedByName,
           COALESCE(c.ModifiedAt, c.CreatedAt) AS LastChangedAt, c.RowVersion
    FROM core.Company AS c
    JOIN core.[User] AS cr ON cr.Id = c.CreatedBy
    LEFT JOIN core.[User] AS m ON m.Id = c.ModifiedBy
    WHERE c.Id = @Id;

    SELECT a.Id, a.CompanyId, a.Iban, a.BankName, a.Currency, a.IsDefault, a.IsActive, a.RowVersion
    FROM core.CompanyBankAccount AS a
    WHERE a.CompanyId = @Id
    ORDER BY a.IsActive DESC, a.IsDefault DESC, a.Currency, a.Id;

    SELECT a.Id, a.CompanyId, a.AddressType, a.Name, a.Address, a.City, a.CitySirutaCode, a.CountyCode, a.CountryCode,     a.PostalCode, a.Phone, a.Email, a.IsDefault, a.IsActive, a.RowVersion
    FROM core.CompanyAddress AS a
    WHERE a.CompanyId = @Id
    ORDER BY a.IsActive DESC, a.AddressType, a.IsDefault DESC, a.Id;

        SELECT k.Id, k.CompanyId, k.Name, k.Role, k.Phone, k.Email, k.Notes, k.IsActive, k.RowVersion, k.BranchId, k.LocationId
        FROM core.CompanyContact AS k
        WHERE k.CompanyId = @Id AND k.BranchId IS NULL AND k.LocationId IS NULL
        ORDER BY k.IsActive DESC, k.Name, k.Id;
END;
