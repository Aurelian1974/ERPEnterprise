CREATE OR ALTER FUNCTION core.fn_CityUat
(
    @SirutaCode int
)
RETURNS TABLE
AS
RETURN
    -- Unitatea administrativ-teritoriala (UAT) a unei localitati SIRUTA (02.01, 3.1.1): localitatea de nivel 3 apartine UAT-ului
    -- parinte, cu exceptia sectoarelor Bucurestiului (Kind 6), care sunt UAT-uri distincte. Municipiul Bucuresti fara sector nu are
    -- UAT determinat (randul lipseste), la fel o localitate fara cod SIRUTA.
    SELECT CASE WHEN c.Kind = 6 OR c.[Level] = 2 THEN c.SirutaCode ELSE c.ParentSirutaCode END AS UatSirutaCode
    FROM core.City AS c
    WHERE c.SirutaCode = @SirutaCode
      AND NOT (c.[Level] = 2 AND EXISTS (SELECT 1 FROM core.City AS s WHERE s.ParentSirutaCode = c.SirutaCode AND s.Kind = 6));
