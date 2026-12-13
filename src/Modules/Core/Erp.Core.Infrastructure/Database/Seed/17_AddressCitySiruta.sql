-- Localitatea SIRUTA pe adresele din Romania (02.01, 3.5; NUCLEU, decizia D5; PLAN-NUCLEU N1.8): adresele fara cod (si versiunile
-- firmei, core.CompanyVersion) se leaga singure cand numele localitatii e unic in judet (core.fn_CityMatch, ca la salvare), cu numele
-- oficial. Seed, nu migrare: foloseste functia si localitatile (14_Cities.sql), care exista abia dupa migrari. Idempotent: atinge doar
-- adresele fara cod. Cele ramase apar in lista „Adrese fără localitate SIRUTA”, unde se aleg pe loc; regula de la salvare e in N1.9.
SET NOCOUNT ON;
SET XACT_ABORT ON;

-- Versiunile firmei intai: core.usp_CompanyVersion_Apply copiaza versiunea valabila in core.Company.
UPDATE t SET CitySirutaCode = m.SirutaCode, City = m.Name
FROM core.CompanyVersion AS t CROSS APPLY core.fn_CityMatch(t.CountyCode, t.City) AS m
WHERE t.CountryCode = 'RO' AND t.CitySirutaCode IS NULL AND t.CountyCode IS NOT NULL;

UPDATE t SET CitySirutaCode = m.SirutaCode, City = m.Name
FROM core.Company AS t CROSS APPLY core.fn_CityMatch(t.CountyCode, t.City) AS m
WHERE t.CountryCode = 'RO' AND t.CitySirutaCode IS NULL AND t.CountyCode IS NOT NULL;

UPDATE t SET CitySirutaCode = m.SirutaCode, City = m.Name
FROM core.CompanyAddress AS t CROSS APPLY core.fn_CityMatch(t.CountyCode, t.City) AS m
WHERE t.CountryCode = 'RO' AND t.CitySirutaCode IS NULL AND t.CountyCode IS NOT NULL;

UPDATE t SET CitySirutaCode = m.SirutaCode, City = m.Name
FROM core.Branch AS t CROSS APPLY core.fn_CityMatch(t.CountyCode, t.City) AS m
WHERE t.CountryCode = 'RO' AND t.CitySirutaCode IS NULL AND t.CountyCode IS NOT NULL;

UPDATE t SET CitySirutaCode = m.SirutaCode, City = m.Name
FROM core.Location AS t CROSS APPLY core.fn_CityMatch(t.CountyCode, t.City) AS m
WHERE t.CountryCode = 'RO' AND t.CitySirutaCode IS NULL AND t.CountyCode IS NOT NULL AND t.City IS NOT NULL;

UPDATE t SET CitySirutaCode = m.SirutaCode, City = m.Name
FROM core.Partner AS t CROSS APPLY core.fn_CityMatch(t.CountyCode, t.City) AS m
WHERE t.CountryCode = 'RO' AND t.CitySirutaCode IS NULL AND t.CountyCode IS NOT NULL;

UPDATE t SET CitySirutaCode = m.SirutaCode, City = m.Name
FROM core.PartnerAddress AS t CROSS APPLY core.fn_CityMatch(t.CountyCode, t.City) AS m
WHERE t.CountryCode = 'RO' AND t.CitySirutaCode IS NULL AND t.CountyCode IS NOT NULL;

DECLARE @Left int =
      (SELECT COUNT(*) FROM core.Company WHERE CountryCode = 'RO' AND CitySirutaCode IS NULL)
    + (SELECT COUNT(*) FROM core.CompanyAddress WHERE CountryCode = 'RO' AND CitySirutaCode IS NULL)
    + (SELECT COUNT(*) FROM core.Branch WHERE CountryCode = 'RO' AND CitySirutaCode IS NULL)
    + (SELECT COUNT(*) FROM core.Location WHERE CountryCode = 'RO' AND CitySirutaCode IS NULL)
    + (SELECT COUNT(*) FROM core.Partner WHERE CountryCode = 'RO' AND CitySirutaCode IS NULL)
    + (SELECT COUNT(*) FROM core.PartnerAddress WHERE CountryCode = 'RO' AND CitySirutaCode IS NULL);
PRINT CONCAT(N'Adrese din România rămase fără localitate SIRUTA: ', @Left, N' (lista „Adrese fără localitate SIRUTA”).');
