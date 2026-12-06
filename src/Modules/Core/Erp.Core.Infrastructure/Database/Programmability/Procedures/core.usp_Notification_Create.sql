CREATE OR ALTER PROCEDURE core.usp_Notification_Create
    @CompanyId  int = NULL,
    @TypeCode   varchar(80),
    @Title      nvarchar(200),
    @Body       nvarchar(1000) = NULL,
    @Link       nvarchar(400) = NULL,
    @EntityType varchar(60) = NULL,
    @EntityId   bigint = NULL,
    @DedupKey   varchar(120) = NULL,
    @Recipients nvarchar(max)
AS
BEGIN
    -- Scrie notificarea pentru fiecare destinatar din JSON [{"userId":1,"inApp":true,"emailMode":1}] (02.01, 4.7), in tranzactia apelantului.
    -- Un destinatar care are deja cheia de deduplicare se omite. Intoarce randurile create (Id, UserId, EmailMode), ca serviciul sa trimita emailurile imediate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO core.Notification (CompanyId, UserId, TypeCode, Title, Body, Link, EntityType, EntityId, DedupKey, InApp, EmailMode)
    OUTPUT inserted.Id, inserted.UserId, inserted.EmailMode
    SELECT @CompanyId, r.UserId, @TypeCode, @Title, @Body, @Link, @EntityType, @EntityId, @DedupKey, r.InApp, r.EmailMode
    FROM OPENJSON(@Recipients) WITH (UserId int '$.userId', InApp bit '$.inApp', EmailMode tinyint '$.emailMode') AS r
    WHERE (r.InApp = 1 OR r.EmailMode > 0)
      AND (@DedupKey IS NULL OR NOT EXISTS (SELECT 1 FROM core.Notification AS n WHERE n.UserId = r.UserId AND n.DedupKey = @DedupKey));
END;
