-- Datele livrate ale Mijloacelor fixe (02.15 M1 3.6 si 3.10): regimurile, profilurile de amortizare, formatele de eticheta, modurile de obtinere, motivele
-- si starile fizice. Doar insereaza (MIG-06): denumirile si activitatea schimbate de client raman; profilurile livrate sunt doar citire (65008).
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE fa.AssetBookType AS target
USING (VALUES
    ('BOOK', N'Contabil (OMFP 1802)',         1, 1, 1),
    ('TAX',  N'Fiscal (Codul fiscal art. 28)', 0, 2, 2),
    ('IFRS', N'IFRS (IAS 16, IAS 38, IAS 36)', 0, 4, 3)
) AS source (Code, Name, IsPosted, BookMask, SortOrder)
ON target.Code = source.Code
WHEN MATCHED AND (target.IsPosted <> source.IsPosted OR target.BookMask <> source.BookMask) THEN
    UPDATE SET IsPosted = source.IsPosted, BookMask = source.BookMask
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, IsPosted, BookMask, SortOrder) VALUES (source.Code, source.Name, source.IsPosted, source.BookMask, source.SortOrder);

-- Profilurile livrate (3.6): start din luna urmatoare PIF-ului, calcul inclusiv in luna iesirii, cota lunara rotunjita cu diferenta in ultima luna.
-- Degresivul: coeficientii 1,5 / 2,0 / 2,5 pe durate de 2–5, 5–10 si peste 10 ani, cu trecerea pe liniar; acceleratul: 50 % in primul an;
-- superacceleratul (art. 28 alin. (8^1), OUG 8/2026): 65 % in primul an, numai fiscal, pentru activele noi din subgrupele 2.1 si 2.4 cu PIF in 2026.
-- AllowedBooks: 1 BOOK, 2 TAX, 4 IFRS; pe unitati produse nu e permis pe TAX.
MERGE fa.DepreciationProfile AS target
USING (VALUES
    ('LIN',     N'Liniar',                              1, NULL,                        NULL,  1, 7),
    ('DEGR-RO', N'Degresiv (AD1), cu trecere pe liniar', 2, N'2-5:1.5;5-10:2.0;10-:2.5', NULL,  1, 7),
    ('ACC-RO',  N'Accelerat, 50 % în primul an',        3, NULL,                        50.00, 1, 7),
    ('SACC-RO', N'Superaccelerat, 65 % în primul an (OUG 8/2026)', 3, NULL,             65.00, 1, 2),
    ('UNIT',    N'Pe unități produse',                  4, NULL,                        NULL,  1, 5),
    ('NONE',    N'Fără amortizare',                     5, NULL,                        NULL,  1, 7)
) AS source (Code, Name, Method, DegressiveCoefficients, AcceleratedFirstYearPct, StartConvention, AllowedBooks)
ON target.CodeKey = UPPER(source.Code)
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, Method, DegressiveCoefficients, AcceleratedFirstYearPct, SwitchToLinear, StartConvention, StopConvention, RoundingMode, UnitsBasis,
        AllowedBooks, IsSystem, CreatedBy)
    VALUES (source.Code, source.Name, source.Method, source.DegressiveCoefficients, source.AcceleratedFirstYearPct, 1, source.StartConvention, 1, 1,
        CASE WHEN source.Method = 4 THEN N'ore de funcționare' END, source.AllowedBooks, 1, 1);

MERGE fa.LabelFormat AS target
USING (VALUES
    ('ET-50x25',    N'Etichetă 50 × 25 mm, cod de bare', 'Code128', 50.00, 25.00, 'InventoryNumber,Name,Company,Location', 2),
    ('ET-40x20-QR', N'Etichetă 40 × 20 mm, cod QR',     'QR',      40.00, 20.00, 'InventoryNumber,Name,CommissioningDate', 2)
) AS source (Code, Name, Symbology, WidthMm, HeightMm, Fields, Material)
ON target.CodeKey = UPPER(source.Code)
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, Symbology, WidthMm, HeightMm, Fields, Material, IsSystem, CreatedBy)
    VALUES (source.Code, source.Name, source.Symbology, source.WidthMm, source.HeightMm, source.Fields, source.Material, 1, 1);

MERGE fa.AcquisitionMode AS target
USING (VALUES
    ('ACHIZ', N'Achiziție',                    'Intake.FromSupplierInvoice'),
    ('PRD',   N'Producție proprie',            'Intake.OwnProduction'),
    ('APT',   N'Aport la capital',             'Intake.Contribution'),
    ('DON',   N'Donație, sponsorizare',        'Intake.Donation'),
    ('LSG',   N'Leasing financiar',            'Intake.FinanceLease'),
    ('PLS',   N'Plus la inventar',             'Intake.CountSurplus'),
    ('SCH',   N'Schimb',                       NULL),
    ('GRP',   N'Transfer în grup',             'Intake.IntraGroup'),
    ('INI',   N'Preluare inițială',            'Intake.OpeningBalance'),
    -- Decontarea investiției în curs (MFI-INC, precizare M2.5): un mod are un singur comportament, deci decontarea are modul ei.
    ('INV',   N'Investiție în curs (decontare)', 'Intake.FromConstruction')
) AS source (Code, Name, IntakeBehavior)
ON target.CodeKey = UPPER(source.Code)
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, IntakeBehavior, IsSystem, CreatedBy) VALUES (source.Code, source.Name, source.IntakeBehavior, 1, 1);

-- Motivele pe tipuri: 1 modificare de valoare, 2 conservare, 3 iesire, 4 casare, 5 durata in afara intervalului, 6 depreciere.
MERGE fa.AssetReason AS target
USING (VALUES
    (1, 'MODERN',  N'Modernizare',                                0),
    (1, 'REPCAP',  N'Reparație capitală',                         0),
    (1, 'REEVAL',  N'Raport de evaluare',                         1),
    (2, 'LIPSCOM', N'Lipsă de comenzi',                           0),
    (2, 'SEZON',   N'Sezonalitate',                               0),
    (3, 'VANZ',    N'Vânzare',                                    0),
    (3, 'DONAT',   N'Donație, sponsorizare acordată',             1),
    (4, 'EXPDNU',  N'Casare la expirarea duratei',                0),
    (4, 'UZFIZ',   N'Uzură fizică, nefuncțional',                 0),
    (4, 'AVARIE',  N'Avarie',                                     1),
    (5, 'SH',      N'Bun second-hand',                            0),
    (5, 'POLITIC', N'Politica firmei privind durata de utilizare', 0),
    (6, 'UZMOR',   N'Uzură morală',                               1),
    (6, 'DETER',   N'Deteriorare',                                1),
    (6, 'AVARIEI', N'Avarie',                                     1),
    -- Kind 7: motivele bonului de mișcare (M4 3.1; pasul M4.1).
    (7, 'REORG',     N'Reorganizare',                            0),
    (7, 'ANG-NOU',   N'Angajat nou',                             0),
    (7, 'PLECARE',   N'Plecarea angajatului',                    0),
    (7, 'REPARATIE', N'Trimis la reparație',                     0),
    (7, 'ALT-SEDIU', N'Mutare la alt sediu',                     0)
) AS source (Kind, Code, Name, RequiresAttachment)
ON target.Kind = source.Kind AND target.CodeKey = UPPER(source.Code)
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Kind, Code, Name, RequiresAttachment, IsSystem, CreatedBy) VALUES (source.Kind, source.Code, source.Name, source.RequiresAttachment, 1, 1);

MERGE fa.AssetCondition AS target
USING (VALUES
    ('BUN',  N'Bună',               0),
    ('UZAT', N'Uzat',               0),
    ('DEF',  N'Defect, reparabil',  0),
    ('NEF',  N'Nefuncțional',       0),
    ('DEPR', N'Depreciat',          1)
) AS source (Code, Name, SuggestsImpairment)
ON target.CodeKey = UPPER(source.Code)
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, Name, SuggestsImpairment, IsSystem, CreatedBy) VALUES (source.Code, source.Name, source.SuggestsImpairment, 1, 1);
