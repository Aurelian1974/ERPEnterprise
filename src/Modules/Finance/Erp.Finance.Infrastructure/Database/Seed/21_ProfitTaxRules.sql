-- Regulile impozitului pe profit (C4 3.6; C4.6b), versionate pe data de vigoare; valorile se verifica pe Codul fiscal in vigoare (titlul II si III).
MERGE fin.ProfitTaxRule AS t
USING (VALUES
    ('PROFIT_RATE', '20170101', 16, N'Cota impozitului pe profit (art. 17)'),
    ('PROTOCOL_PCT', '20160101', 2, N'Cheltuieli de protocol deductibile: % din profitul contabil plus cheltuielile de protocol (art. 25 alin. 3 lit. a)'),
    ('SOCIAL_PCT', '20160101', 5, N'Cheltuieli sociale deductibile: % din cheltuielile cu salariile personalului (art. 25 alin. 3 lit. b)'),
    ('SPONSORSHIP_TURNOVER_PCT', '20160101', 0.75, N'Sponsorizări scăzute din impozit: cel mult % din cifra de afaceri (art. 25 alin. 4 lit. i)'),
    ('SPONSORSHIP_TAX_PCT', '20160101', 20, N'Sponsorizări scăzute din impozit: cel mult % din impozitul pe profit datorat (art. 25 alin. 4 lit. i)'),
    ('LOSS_PROFIT_PCT', '20160101', 100, N'Pierderea fiscală recuperată: cel mult % din profitul impozabil (art. 31)'),
    ('LOSS_PROFIT_PCT', '20240101', 70, N'Pierderea fiscală recuperată: cel mult % din profitul impozabil (art. 31, de la 2024)'),
    ('LOSS_YEARS', '20160101', 7, N'Pierderea fiscală se recuperează în anii consecutivi (art. 31), pentru pierderile anului'),
    ('LOSS_YEARS', '20240101', 5, N'Pierderea fiscală se recuperează în anii consecutivi (art. 31), pentru pierderile din 2024'),
    ('MICRO_RATE', '20260101', 1, N'Cota impozitului pe veniturile microîntreprinderilor (art. 51)'),
    ('MICRO_THRESHOLD_EUR', '20250101', 250000, N'Plafonul veniturilor microîntreprinderii, în euro (art. 47, 52)'),
    ('MICRO_THRESHOLD_EUR', '20260101', 100000, N'Plafonul veniturilor microîntreprinderii, în euro (art. 47, 52)'),
    ('D100_CODE_PROFIT', '20160101', 103, N'Codul obligației impozitului pe profit în D100 (nomenclatorul ANAF)'),
    ('D100_CODE_MICRO', '20160101', 121, N'Codul obligației impozitului pe veniturile microîntreprinderilor în D100 (nomenclatorul ANAF)'),
    ('D101_CODE', '20160101', 103, N'Codul obligației în D101 pentru persoanele juridice române (nomenclatorul ANAF)')
) AS s (Code, ValidFrom, Value, Description)
ON t.Code = s.Code AND t.ValidFrom = s.ValidFrom
WHEN MATCHED AND (t.Value <> s.Value OR t.Description <> s.Description) THEN
    UPDATE SET Value = s.Value, Description = s.Description
WHEN NOT MATCHED THEN
    INSERT (Code, ValidFrom, Value, Description, CreatedBy) VALUES (s.Code, s.ValidFrom, s.Value, s.Description, 1);

-- Tratamentul fiscal livrat al conturilor noi (C4.6b): 6458 cheltuieli sociale (5), doar pe conturile ramase pe tratamentul implicit.
UPDATE a SET TaxTreatment = 5, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
FROM fin.GlAccount AS a JOIN fin.ChartOfAccounts AS c ON c.Id = a.ChartId AND c.Kind = 1
WHERE a.Code = N'6458' AND a.TaxTreatment = 1;
