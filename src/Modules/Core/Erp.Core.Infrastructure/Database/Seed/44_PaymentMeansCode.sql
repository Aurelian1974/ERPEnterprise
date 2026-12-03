-- Codurile UNCL 4461 acceptate de e-Factura (CIUS-RO), folosite de modalitatile de plata (02.03, V1 3.8; Nucleu 3.5). Doar din kit: MERGE pe Code
-- (MIG-06) adauga ce lipseste si reia denumirile, fara stergeri.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.PaymentMeansCode AS target
USING (VALUES
    ('1',   N'Instrument nedefinit',                        N'Instrument not defined'),
    ('10',  N'Numerar',                                     N'In cash'),
    ('20',  N'Cec',                                         N'Cheque'),
    ('30',  N'Transfer de credit',                          N'Credit transfer'),
    ('31',  N'Transfer în debit',                           N'Debit transfer'),
    ('42',  N'Plată într-un cont bancar',                   N'Payment to bank account'),
    ('48',  N'Card bancar',                                 N'Bank card'),
    ('49',  N'Debit direct',                                N'Direct debit'),
    ('57',  N'Acord permanent',                             N'Standing agreement'),
    ('58',  N'Transfer de credit SEPA',                     N'SEPA credit transfer'),
    ('59',  N'Debit direct SEPA',                           N'SEPA direct debit'),
    ('68',  N'Serviciu de plată online',                    N'Online payment service'),
    ('97',  N'Compensare între parteneri',                  N'Clearing between partners'),
    ('ZZZ', N'Instrument convenit de comun acord',          N'Mutually defined')
) AS source (Code, NameRo, NameEn)
ON target.Code = source.Code
WHEN MATCHED AND (target.NameRo <> source.NameRo OR target.NameEn <> source.NameEn) THEN
    UPDATE SET NameRo = source.NameRo, NameEn = source.NameEn, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, NameRo, NameEn, CreatedBy) VALUES (source.Code, source.NameRo, source.NameEn, 1);
