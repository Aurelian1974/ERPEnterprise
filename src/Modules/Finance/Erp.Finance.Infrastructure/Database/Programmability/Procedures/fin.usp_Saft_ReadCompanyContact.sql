CREATE OR ALTER PROCEDURE fin.usp_Saft_ReadCompanyContact
    @CompanyId  int
AS
BEGIN
    -- Datele de contact ale firmei pentru antetul D406 (schema SAF-T 2.4.9: Contact cu telefon, cel putin un BankAccount; 02.15 M7.6): telefonul si
    -- e-mailul firmei, apoi conturile IBAN active (implicitul intai).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT c.Phone, c.Email FROM core.Company AS c WHERE c.Id = @CompanyId;
    SELECT b.Iban FROM core.CompanyBankAccount AS b WHERE b.CompanyId = @CompanyId AND b.IsActive = 1 ORDER BY b.IsDefault DESC, b.Id;
END;
