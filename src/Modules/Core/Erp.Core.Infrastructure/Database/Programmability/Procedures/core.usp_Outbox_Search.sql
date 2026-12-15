CREATE OR ALTER PROCEDURE core.usp_Outbox_Search
    @UserId    int,
    @Status    tinyint = NULL,
    @EventType nvarchar(200) = NULL,
    @From      datetime2(3) = NULL,
    @To        datetime2(3) = NULL,
    @Search    nvarchar(100) = NULL,
    @Offset    int = 0,
    @PageSize  int = 50
AS
BEGIN
    -- SP-25, exceptie: ecran pe mai multe firme: firmele vin din drepturile actorului (@ActorId, core.fn_UserCompanies), nu dintr-o singura firma.
    -- Lista monitorului de integrari (02.01, 4.5; macheta 07i), cele mai noi intai, doar citire. Vizibilitatea pe firme ca in
    -- core.usp_Outbox_Summary. @From inclusiv, @To exclusiv (UTC, pe CreatedAt). @Search e deja protejat pentru LIKE: cauta in continut
    -- (numarul documentului, numele partenerului), in tipul evenimentului si Id-ul exact al mesajului, evenimentului sau corelarii.
    -- Intoarce, in ordine: pagina (cu TotalCount); tipurile de evenimente vizibile (pentru filtru).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    CREATE TABLE #Companies (Id int NOT NULL PRIMARY KEY);
    INSERT INTO #Companies (Id) SELECT f.CompanyId FROM core.fn_UserCompanies(@UserId, N'Core.Integration.Monitor') AS f;
    DECLARE @AllCompanies bit = CASE WHEN EXISTS (SELECT 1 FROM core.Company AS c WHERE NOT EXISTS (SELECT 1 FROM #Companies AS x WHERE x.Id = c.Id))
                                     THEN 0 ELSE 1 END;
    DECLARE @SearchId bigint = TRY_CAST(@Search AS bigint);
    DECLARE @SearchGuid uniqueidentifier = TRY_CAST(@Search AS uniqueidentifier);

    WITH Filtered AS (
        SELECT o.Id, COUNT(*) OVER () AS TotalCount
        FROM core.Outbox AS o
        WHERE (o.CompanyId IN (SELECT x.Id FROM #Companies AS x) OR (o.CompanyId IS NULL AND @AllCompanies = 1))
          AND (@Status IS NULL OR o.Status = @Status)
          AND (@EventType IS NULL OR o.EventType = @EventType)
          AND (@From IS NULL OR o.CreatedAt >= @From)
          AND (@To IS NULL OR o.CreatedAt < @To)
          AND (@Search IS NULL OR o.Id = @SearchId OR o.EventId = @SearchGuid OR o.CorrelationId = @SearchGuid
               OR o.EventType LIKE N'%' + @Search + N'%' OR o.Payload LIKE N'%' + @Search + N'%')
        ORDER BY o.Id DESC
        OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
    )
    SELECT o.Id, o.CreatedAt, o.EventType, o.EventVersion, c.Name AS CompanyName, o.Status, o.Attempts, o.ProcessedAt,
           CASE WHEN o.ProcessedAt IS NULL THEN NULL ELSE DATEDIFF_BIG(millisecond, o.CreatedAt, o.ProcessedAt) END AS DurationMs,
           o.LastError, f.TotalCount
    FROM Filtered AS f
    JOIN core.Outbox AS o ON o.Id = f.Id
    LEFT JOIN core.Company AS c ON c.Id = o.CompanyId
    ORDER BY o.Id DESC;

    SELECT DISTINCT o.EventType
    FROM core.Outbox AS o
    WHERE (o.CompanyId IN (SELECT x.Id FROM #Companies AS x) OR (o.CompanyId IS NULL AND @AllCompanies = 1))
    ORDER BY o.EventType;
END;
