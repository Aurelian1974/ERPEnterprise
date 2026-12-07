-- Motivele de scutire si de neimpozitare (02.03 V5 3.4, 3.8): codurile VATEX ale listei CEF folosite de EN 16931 / CIUS-RO (BT-121), cu mentiunea din
-- Codul fiscal (BT-120). Doar din kit: MERGE pe cod (MIG-06) adauga ce lipseste si reia textele, fara stergeri. Lista si textele se verifica la fiecare
-- versiune a listei VATEX (registrul CEF de artefacte eInvoicing) si cu consultantul fiscal la punerea in functiune (ca regulile e-Transport).
-- IsDefault: motivul propus automat de Vanzari pe categorie (K livrare intracomunitara, G export, AE taxare inversa, O in afara sferei).
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.VatExemptionReason AS target
USING (VALUES
    ('VATEX-EU-IC',   'K',  N'Livrare intracomunitară de bunuri',                N'Scutit cu drept de deducere, art. 294 alin. (2) lit. a) Cod fiscal', N'art. 294 alin. (2) lit. a)', 1),
    ('VATEX-EU-G',    'G',  N'Export în afara Uniunii Europene',                 N'Scutit cu drept de deducere, art. 294 alin. (1) lit. a) Cod fiscal', N'art. 294 alin. (1) lit. a)', 1),
    ('VATEX-EU-AE',   'AE', N'Taxare inversă',                                   N'Taxare inversă, art. 331 Cod fiscal',                                 N'art. 331',                   1),
    ('VATEX-EU-O',    'O',  N'Operațiune în afara sferei de aplicare a TVA',     N'Operațiune neimpozabilă în România (în afara sferei de aplicare a TVA)', NULL,                     1),
    ('VATEX-EU-132',  'E',  N'Scutire pentru activități de interes general',     N'Scutit fără drept de deducere, art. 292 alin. (1) Cod fiscal',       N'art. 292 alin. (1)',         0),
    ('VATEX-EU-135',  'E',  N'Scutire pentru operațiuni financiare și închirieri', N'Scutit fără drept de deducere, art. 292 alin. (2) Cod fiscal',     N'art. 292 alin. (2)',         0),
    ('VATEX-EU-143',  'E',  N'Scutire la import',                                N'Scutit, art. 293 Cod fiscal',                                         N'art. 293',                   0),
    ('VATEX-EU-148',  'E',  N'Scutire pentru transportul internațional',         N'Scutit cu drept de deducere, art. 294 alin. (1) Cod fiscal',         N'art. 294 alin. (1)',         0),
    ('VATEX-EU-151',  'E',  N'Scutire pentru misiuni diplomatice și organisme internaționale', N'Scutit cu drept de deducere, art. 294 alin. (2) Cod fiscal', N'art. 294 alin. (2)',     0),
    ('VATEX-EU-79-C', 'E',  N'Sume încasate în numele și în contul clientului',  N'Sume care nu se cuprind în baza de impozitare, art. 286 alin. (4) lit. c) Cod fiscal', N'art. 286 alin. (4) lit. c)', 0),
    -- Fara cod VATEX in lista CEF: in e-Factura merge doar textul (BT-120), nu codul (Vanzari, F3 4.7, factura de penalitati; de confirmat cu consultantul).
    ('RO-286-4-B',    'E',  N'Penalități și daune-interese (în afara bazei de impozitare)', N'Sumă care nu se cuprinde în baza de impozitare a TVA, art. 286 alin. (4) lit. b) Cod fiscal', N'art. 286 alin. (4) lit. b)', 0)
) AS source (Code, VatCategoryCode, Name, MentionText, LegalReference, IsDefault)
ON target.Code = source.Code
WHEN MATCHED AND (target.VatCategoryCode <> source.VatCategoryCode OR target.Name <> source.Name OR target.MentionText <> source.MentionText
        OR target.LegalReference IS DISTINCT FROM source.LegalReference OR target.IsDefault <> source.IsDefault) THEN
    UPDATE SET VatCategoryCode = source.VatCategoryCode, Name = source.Name, MentionText = source.MentionText, LegalReference = source.LegalReference,
        IsDefault = source.IsDefault, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, VatCategoryCode, Name, MentionText, LegalReference, IsDefault, CreatedBy)
    VALUES (source.Code, source.VatCategoryCode, source.Name, source.MentionText, source.LegalReference, source.IsDefault, 1);
