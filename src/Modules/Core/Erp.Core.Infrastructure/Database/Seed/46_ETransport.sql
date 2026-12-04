-- Tipurile de operatiune si scopurile e-Transport (02.03 V4 3.7; schema declaratiei ANAF). Scope: 1 national · 2 intracomunitar · 3 import / export.
-- Doar din kit: MERGE pe cod (MIG-06) adauga ce lipseste si reia denumirile, fara stergeri. Lista se verifica la fiecare versiune a schemei ANAF.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.ETransportOperationType AS target
USING (VALUES
    ('10', N'Achiziție intracomunitară',                                     2),
    ('12', N'Operațiuni în sistem lohn (UE) - intrare',                      2),
    ('14', N'Stocuri la dispoziția clientului (call-off stock) - intrare',   2),
    ('20', N'Livrare intracomunitară',                                       2),
    ('22', N'Operațiuni în sistem lohn (UE) - ieșire',                       2),
    ('24', N'Stocuri la dispoziția clientului (call-off stock) - ieșire',    2),
    ('30', N'Transport pe teritoriul național',                              1),
    ('40', N'Import',                                                        3),
    ('50', N'Export',                                                        3),
    ('60', N'Tranzacție intracomunitară - intrare pentru depozitare',        2),
    ('70', N'Tranzacție intracomunitară - ieșire după depozitare',           2)
) AS source (Code, Name, Scope)
ON target.Code = source.Code
WHEN MATCHED AND (target.Name <> source.Name OR target.Scope <> source.Scope) THEN
    UPDATE SET Name = source.Name, Scope = source.Scope, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, Scope, CreatedBy) VALUES (source.Code, source.Name, source.Scope, 1);

MERGE core.ETransportPurpose AS target
USING (VALUES
    ('30', '101',  N'Comercializare'),
    ('30', '704',  N'Transfer între gestiuni'),
    ('30', '705',  N'Bunuri puse la dispoziția clientului'),
    ('30', '9901', N'Altele'),
    ('20', '101',  N'Comercializare'),
    ('20', '201',  N'Producție'),
    ('20', '301',  N'Gratuități'),
    ('20', '401',  N'Echipament comercial'),
    ('20', '501',  N'Mijloace fixe'),
    ('20', '601',  N'Consum propriu'),
    ('20', '703',  N'Operațiuni de livrare cu instalare'),
    ('20', '801',  N'Leasing financiar sau operațional'),
    ('20', '802',  N'Bunuri în garanție'),
    ('20', '901',  N'Operațiuni scutite'),
    ('20', '1001', N'Investiție în curs'),
    ('20', '1101', N'Donații, ajutoare'),
    ('20', '9901', N'Altele'),
    ('10', '101',  N'Comercializare'),
    ('10', '201',  N'Producție'),
    ('10', '9901', N'Altele'),
    ('50', '9999', N'Același cu operațiunea'),
    ('40', '9999', N'Același cu operațiunea'),
    ('14', '9999', N'Același cu operațiunea'),
    ('24', '9999', N'Același cu operațiunea'),
    ('12', '9999', N'Același cu operațiunea'),
    ('22', '9999', N'Același cu operațiunea'),
    ('60', '9999', N'Același cu operațiunea'),
    ('70', '9999', N'Același cu operațiunea')
) AS source (OperationTypeCode, Code, Name)
ON target.OperationTypeCode = source.OperationTypeCode AND target.Code = source.Code
WHEN MATCHED AND target.Name <> source.Name THEN
    UPDATE SET Name = source.Name, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (OperationTypeCode, Code, Name, CreatedBy) VALUES (source.OperationTypeCode, source.Code, source.Name, 1);
