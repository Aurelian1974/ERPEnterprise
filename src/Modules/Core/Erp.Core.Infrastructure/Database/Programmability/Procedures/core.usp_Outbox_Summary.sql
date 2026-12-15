CREATE OR ALTER PROCEDURE core.usp_Outbox_Summary
    @UserId int,
    @Now    datetime2(3)
AS
BEGIN
    -- SP-25, exceptie: ecran pe mai multe firme: firmele vin din drepturile actorului (@ActorId, core.fn_UserCompanies), nu dintr-o singura firma.
    -- Contoarele monitorului de integrari (02.01, 4.5 si 10; macheta 07i): mesajele in asteptare (si cel mai vechi), cele esuate definitiv,
    -- cele procesate in ultimele 24 de ore si timpul lor mediu de procesare (de la scriere la livrare, in milisecunde). Se vad mesajele
    -- firmelor pe care utilizatorul are Core.Integration.Monitor; cele fara firma doar cu dreptul pe toate firmele (ca la Audit).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    CREATE TABLE #Companies (Id int NOT NULL PRIMARY KEY);
    INSERT INTO #Companies (Id) SELECT f.CompanyId FROM core.fn_UserCompanies(@UserId, N'Core.Integration.Monitor') AS f;
    DECLARE @AllCompanies bit = CASE WHEN EXISTS (SELECT 1 FROM core.Company AS c WHERE NOT EXISTS (SELECT 1 FROM #Companies AS x WHERE x.Id = c.Id))
                                     THEN 0 ELSE 1 END;
    DECLARE @Since datetime2(3) = DATEADD(hour, -24, @Now);

    SELECT
        COUNT(CASE WHEN o.Status = 0 THEN 1 END) AS Pending,
        MIN(CASE WHEN o.Status = 0 THEN o.CreatedAt END) AS OldestPendingAt,
        COUNT(CASE WHEN o.Status = 2 THEN 1 END) AS Failed,
        COUNT(CASE WHEN o.Status = 1 AND o.ProcessedAt >= @Since THEN 1 END) AS ProcessedLast24h,
        AVG(CASE WHEN o.Status = 1 AND o.ProcessedAt >= @Since THEN CAST(DATEDIFF_BIG(millisecond, o.CreatedAt, o.ProcessedAt) AS bigint) END)
            AS AverageProcessingMs
    FROM core.Outbox AS o
    WHERE (o.Status <> 1 OR o.ProcessedAt >= @Since)
      AND (o.CompanyId IN (SELECT x.Id FROM #Companies AS x) OR (o.CompanyId IS NULL AND @AllCompanies = 1));
END;
