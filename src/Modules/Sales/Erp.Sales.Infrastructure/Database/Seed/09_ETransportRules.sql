-- Regulile e-Transport livrate (02.03 V4 3.7, decizia 6): comune firmelor (CompanyId gol, IsSystem). Reproduc OUG 41/2022 cu modificarile in vigoare
-- la instalare: transporturile intracomunitare si internationale cer mereu UIT; cele nationale, pentru bunurile cu risc fiscal ridicat (prefixele NC
-- de mai jos, ca exemplu de configurare: capitolele 02, 07, 08, 22 si cateva pozitii), peste 500 kg masa bruta sau 10.000 lei fara TVA pe transport.
-- Lista si pragurile SE VERIFICA cu consultantul fiscal al fiecarei firme la punerea in functiune; o schimbare de lege e o regula noua cu ValidFrom.
-- MERGE pe cod (MIG-06): se adauga doar ce lipseste; firma poate dezactiva o regula livrata si isi poate adauga reguli proprii.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE sales.ETransportRule AS target
USING (VALUES
    (N'UE',     N'Transport intracomunitar (achiziții și livrări)',   2, NULL,                                       0,   0,     2),
    (N'INTL',   N'Import și export',                                  3, NULL,                                       0,   0,     2),
    (N'RISC-RO', N'Bunuri cu risc fiscal ridicat, transport național', 1,
        N'0201,0202,0203,0204,0207,0701,0702,0703,0704,0705,0706,0707,0708,0709,0710,0711,0712,0713,0714,0801,0802,0803,0804,0805,0806,0807,0808,0809,0810,0811,0812,0813,0814,2201,2202,2203,2204,2205,2206,2207,2208,2501,6101,6102,6103,6104,6105,6106,6107,6108,6109,6110,6111,6112,6113,6114,6115,6116,6117,6201,6202,6203,6204,6205,6206,6207,6208,6209,6210,6211,6212,6213,6214,6215,6216,6217,6401,6402,6403,6404,6405',
        500, 10000, 1)
) AS source (Code, Name, Scope, CnCodePrefixes, MinGrossWeightKg, MinValueRon, ThresholdBasis)
ON target.CompanyId IS NULL AND target.CodeKey = UPPER(source.Code)
WHEN NOT MATCHED BY TARGET THEN
    INSERT (CompanyId, Code, Name, Scope, CnCodePrefixes, MinGrossWeightKg, MinValueRon, ThresholdBasis, ValidFrom, IsActive, IsSystem, CreatedBy)
    VALUES (NULL, source.Code, source.Name, source.Scope, source.CnCodePrefixes, source.MinGrossWeightKg, source.MinValueRon, source.ThresholdBasis,
        '2022-07-01', 1, 1, 1);
