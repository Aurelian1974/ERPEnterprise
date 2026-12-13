CREATE OR ALTER FUNCTION core.fn_CityProposals
(
    @CountyCode nvarchar(3),
    @City       nvarchar(100)
)
RETURNS TABLE
AS
RETURN
    -- Propunerile pentru o localitate negasita sau ambigua (D5, N1.8-N1.10): cel mult sase localitati SIRUTA active din judet,
    -- intai cele cu exact acelasi nume (satele omonime), apoi cele cu acelasi inceput (trei litere), cele mai apropiate ca lungime.
    -- Prefixele uzuale („Mun.”, „Oraș”, „Comuna”, „Sat”) se ignora, ca in fn_CityMatch; in Bucuresti se propun si sectoarele.
    WITH Input AS (
        SELECT LTRIM(RTRIM(@City)) COLLATE Latin1_General_100_CI_AI_SC_UTF8 AS Text
    ),
    Clean AS (
        SELECT LTRIM(CASE
                   WHEN i.Text LIKE N'municipiul %' THEN SUBSTRING(i.Text, 12, 100)
                   WHEN i.Text LIKE N'mun. %' OR i.Text LIKE N'mun %' THEN SUBSTRING(i.Text, CHARINDEX(N' ', i.Text) + 1, 100)
                   WHEN i.Text LIKE N'oras %' THEN SUBSTRING(i.Text, 6, 100)
                   WHEN i.Text LIKE N'comuna %' THEN SUBSTRING(i.Text, 8, 100)
                   WHEN i.Text LIKE N'sat %' THEN SUBSTRING(i.Text, 5, 100)
                   ELSE i.Text END) AS Name
        FROM Input AS i
    )
    SELECT TOP (6) c.SirutaCode, c.Name,
           CAST(CASE WHEN c.NameSearch = x.Name THEN 0 WHEN c.Kind = 6 THEN 2 ELSE 1 END AS tinyint) AS [Rank],
           ABS(LEN(c.Name) - LEN(x.Name)) AS Distance
    FROM core.City AS c
    CROSS JOIN Clean AS x
    WHERE c.CountyCode = @CountyCode AND c.[Level] = 3 AND c.IsActive = 1 AND LEN(x.Name) >= 2
      AND (c.NameSearch LIKE LEFT(x.Name, 3) + N'%' OR (@CountyCode = N'B' AND c.Kind = 6))
    ORDER BY [Rank], Distance, c.Name;
