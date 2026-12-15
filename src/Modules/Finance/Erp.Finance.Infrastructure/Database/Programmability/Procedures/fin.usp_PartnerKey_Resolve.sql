CREATE OR ALTER PROCEDURE fin.usp_PartnerKey_Resolve
    @Keys  nvarchar(max)
AS
BEGIN
    -- Partenerii unui fisier de import (Fin 1.28, soldurile initiale din Excel): cheia data (codul partenerului sau codul fiscal) si Id-ul
    -- partenerului activ; codul are prioritate fata de codul fiscal, iar o cheie cu mai multi parteneri ramane nerezolvata (Ambiguous = 1).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT k.[Key], MIN(m.PartnerId) AS PartnerId, CAST(CASE WHEN COUNT(DISTINCT m.PartnerId) > 1 THEN 1 ELSE 0 END AS bit) AS Ambiguous
    FROM (SELECT DISTINCT LTRIM(RTRIM(j.[value])) COLLATE DATABASE_DEFAULT AS [Key] FROM OPENJSON(@Keys) AS j) AS k
    CROSS APPLY (
        SELECT p.Id AS PartnerId FROM core.Partner AS p WHERE p.IsActive = 1 AND p.CodeKey = UPPER(k.[Key])
        UNION ALL
        SELECT p.Id FROM core.Partner AS p WHERE p.IsActive = 1 AND p.FiscalCode = k.[Key]
          AND NOT EXISTS (SELECT 1 FROM core.Partner AS c WHERE c.IsActive = 1 AND c.CodeKey = UPPER(k.[Key]))) AS m
    GROUP BY k.[Key];
END;
