-- Regulile e-Factura livrate (02.03 V5 3.7): comune firmelor (CompanyId gol, IsSystem). Reproduc regimul in vigoare la instalare (OUG 120/2021
-- cu modificarile ulterioare): B2B si B2G din 01.01.2024, B2C din 01.01.2025; clientii nerezidenti dupa setarea firmei EInvoiceForeignPartners.
-- Regulile SE VERIFICA cu consultantul fiscal la punerea in functiune; o schimbare de lege e o regula noua cu ValidFrom (a firmei).
-- MERGE pe cod (MIG-06): se adauga doar ce lipseste.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE sales.EInvoiceScopeRule AS target
USING (VALUES
    (N'RO-PJ',  N'Persoane juridice din România (B2B, B2G)', 1, 1, '2024-01-01', N'OUG 120/2021, art. 10 alin. (1)'),
    (N'RO-PF',  N'Persoane fizice din România (B2C)',         2, 1, '2025-01-01', N'OUG 120/2021, art. 10 alin. (1^1)'),
    (N'UE',     N'Clienți din Uniunea Europeană',             3, 2, '2024-01-01', N'Setarea firmei (trimitere opțională)'),
    (N'NON-UE', N'Clienți din afara Uniunii Europene',        4, 2, '2024-01-01', N'Setarea firmei (trimitere opțională)')
) AS source (Code, Name, PartnerScope, Mode, ValidFrom, LegalBasis)
ON target.CompanyId IS NULL AND target.CodeKey = UPPER(source.Code)
WHEN NOT MATCHED BY TARGET THEN
    INSERT (CompanyId, Code, Name, PartnerScope, Mode, ValidFrom, LegalBasis, IsActive, IsSystem, CreatedBy)
    VALUES (NULL, source.Code, source.Name, source.PartnerScope, source.Mode, source.ValidFrom, source.LegalBasis, 1, 1, 1);
