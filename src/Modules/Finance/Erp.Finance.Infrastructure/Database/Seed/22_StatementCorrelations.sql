-- Corelatiile oficiale ale situatiilor financiare (02.02, C5 3.6; OMF 2036/2025, structura ANAF S1002/S1003/S1005, „formule de calcul
-- suplimentare intre formulare”), pe varianta: BL entitati mari si mijlocii, BS entitati mici, UU microentitati. Expresia compara doua parti
-- (=, >=, <=) peste randurile formularelor (F40 pe numerotarea ordinului MF); totalurile din interiorul formularelor sunt chiar formulele
-- randurilor. Livrate si versionate pe data (MIG-06); de confirmat la fiecare ordin anual.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Rules TABLE (Variant char(2), Code varchar(20), Description nvarchar(300), Expression nvarchar(1000));
INSERT INTO @Rules VALUES
    ('BL', 'F10_BAL', N'Capitaluri – total = active imobilizate + active circulante + cheltuieli în avans - datorii - provizioane - venituri în avans', N'[F10.103] = [F10.25] + [F10.41] + [F10.42] - [F10.53] - [F10.64] - [F10.68] - [F10.79]'),
    ('BL', 'F10_F20_P', N'Profitul exercițiului din bilanț (rd. 97) = profitul net din contul de profit și pierdere (rd. 69)', N'[F10.97] = [F20.69]'),
    ('BL', 'F10_F20_L', N'Pierderea exercițiului din bilanț (rd. 98) = pierderea netă din contul de profit și pierdere (rd. 70)', N'[F10.98] = [F20.70]'),
    ('BL', 'F10_CAP', N'Capitalul și rezervele nu sunt negative (rd. 85 + rd. 91 ≥ 0)', N'[F10.85] + [F10.91] >= 0'),
    ('BL', 'F10_F40_N', N'Imobilizările necorporale din bilanț = valorile nete din F40', N'[F10.07] = [F40.06.5] - [F40.25.5] - [F40.41.5]'),
    ('BL', 'F10_F40_C', N'Imobilizările corporale din bilanț = valorile nete din F40 (cu activele biologice)', N'[F10.17] = [F40.17.5] + [F40.18.5] - [F40.33.5] - [F40.34.5] - [F40.52.5] - [F40.53.5]'),
    ('BL', 'F10_F40_F', N'Imobilizările financiare din bilanț = valorile nete din F40', N'[F10.24] = [F40.20.5] - [F40.55.5]'),
    ('BS', 'F10_BAL', N'Capitaluri – total = active imobilizate + active circulante + cheltuieli în avans - datorii - provizioane - venituri în avans', N'[F10.49] = [F10.04] + [F10.09] + [F10.10] - [F10.13] - [F10.16] - [F10.17] - [F10.18]'),
    ('BS', 'F10_F20_P', N'Profitul exercițiului din bilanț (rd. 43) = profitul net din contul de profit și pierdere (rd. 69)', N'[F10.43] = [F20.69]'),
    ('BS', 'F10_F20_L', N'Pierderea exercițiului din bilanț (rd. 44) = pierderea netă din contul de profit și pierdere (rd. 70)', N'[F10.44] = [F20.70]'),
    ('BS', 'F10_CAP', N'Capitalul și rezervele nu sunt negative (rd. 29 + rd. 37 ≥ 0)', N'[F10.29] + [F10.37] >= 0'),
    ('BS', 'F10_F40_N', N'Imobilizările necorporale din bilanț = valorile nete din F40', N'[F10.01] = [F40.06.5] - [F40.25.5] - [F40.41.5]'),
    ('BS', 'F10_F40_C', N'Imobilizările corporale din bilanț = valorile nete din F40 (cu activele biologice)', N'[F10.02] = [F40.17.5] + [F40.18.5] - [F40.33.5] - [F40.34.5] - [F40.52.5] - [F40.53.5]'),
    ('BS', 'F10_F40_F', N'Imobilizările financiare din bilanț = valorile nete din F40', N'[F10.03] = [F40.20.5] - [F40.55.5]'),
    ('UU', 'F10_BAL', N'Capitaluri – total = active imobilizate + active circulante + cheltuieli în avans - datorii - provizioane - venituri în avans', N'[F10.49] = [F10.04] + [F10.09] + [F10.10] - [F10.13] - [F10.16] - [F10.17] - [F10.18]'),
    ('UU', 'F10_F20_P', N'Profitul exercițiului din bilanț (rd. 43) = profitul net din contul prescurtat de profit și pierdere (rd. 08)', N'[F10.43] = [F20.08]'),
    ('UU', 'F10_F20_L', N'Pierderea exercițiului din bilanț (rd. 44) = pierderea netă din contul prescurtat de profit și pierdere (rd. 09)', N'[F10.44] = [F20.09]'),
    ('UU', 'F10_CAP', N'Capitalul și rezervele nu sunt negative (rd. 29 + rd. 37 ≥ 0)', N'[F10.29] + [F10.37] >= 0'),
    ('UU', 'F10_F40_N', N'Imobilizările necorporale din bilanț = valorile nete din F40', N'[F10.01] = [F40.06.5] - [F40.25.5] - [F40.41.5]'),
    ('UU', 'F10_F40_C', N'Imobilizările corporale din bilanț = valorile nete din F40 (cu activele biologice)', N'[F10.02] = [F40.17.5] + [F40.18.5] - [F40.33.5] - [F40.34.5] - [F40.52.5] - [F40.53.5]'),
    ('UU', 'F10_F40_F', N'Imobilizările financiare din bilanț = valorile nete din F40', N'[F10.03] = [F40.20.5] - [F40.55.5]');

MERGE fin.StatementCorrelation AS target
USING @Rules AS source
ON target.Variant = source.Variant AND target.Code = source.Code AND target.ValidFrom = '2025-01-01'
WHEN MATCHED AND (target.Description <> source.Description OR target.Expression <> source.Expression) THEN
    UPDATE SET Description = source.Description, Expression = source.Expression
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Variant, Code, Description, Expression, ValidFrom, CreatedBy) VALUES (source.Variant, source.Code, source.Description, source.Expression, '2025-01-01', 1);
