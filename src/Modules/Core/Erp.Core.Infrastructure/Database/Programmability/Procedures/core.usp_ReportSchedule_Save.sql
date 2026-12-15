CREATE OR ALTER PROCEDURE core.usp_ReportSchedule_Save
    @UserId         int,
    @CompanyId      int,
    @Id             int = NULL,
    @ReportViewId   int,
    @Frequency      tinyint,
    @RunTime        time(0),
    @DayOfWeek      tinyint = NULL,
    @DayOfMonth     tinyint = NULL,
    @Format         tinyint,
    @SendOnlyIfRows bit = 0,
    @IsActive       bit = 1,
    @NextRunAt      datetime2(3) = NULL,
    @RecipientsJson nvarchar(max),
    @RowVersion     varbinary(8) = NULL
AS
BEGIN
    -- Creeaza sau modifica o programare proprie (02.01, 3.5; A4.3). 50061: vizualizarea nu exista sau nu e vizibila utilizatorului; 50065: programarea nu e a lui;
    -- 50064: un destinatar nu e utilizator activ al firmei, cu email, sau lista e goala; 50066: versiune depasita. Destinatarii se inlocuiesc integral.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.ReportView AS v
                   WHERE v.Id = @ReportViewId AND v.CompanyId = @CompanyId
                     AND (v.OwnerUserId = @UserId
                          OR EXISTS (SELECT 1 FROM core.UserRoleAssignment AS a WHERE a.UserId = @UserId AND a.RoleId = v.SharedWithRoleId AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId))))
        THROW 50061, N'Vizualizarea nu există sau nu vă este accesibilă.', 1;

    IF @Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ReportSchedule WHERE Id = @Id AND CompanyId = @CompanyId AND OwnerUserId = @UserId)
        THROW 50065, N'Programarea nu există sau nu vă aparține.', 1;

    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date);
    DECLARE @Recipients TABLE (UserId int NOT NULL PRIMARY KEY);
    INSERT @Recipients (UserId) SELECT DISTINCT CAST(j.value AS int) FROM OPENJSON(@RecipientsJson) AS j;

    IF NOT EXISTS (SELECT 1 FROM @Recipients)
       OR EXISTS (SELECT 1 FROM @Recipients AS r
                  WHERE NOT EXISTS (SELECT 1 FROM core.[User] AS u
                                    WHERE u.Id = r.UserId AND u.IsActive = 1 AND u.Email IS NOT NULL AND (u.ValidUntil IS NULL OR u.ValidUntil >= @Today)
                                      AND EXISTS (SELECT 1 FROM core.UserRoleAssignment AS a WHERE a.UserId = u.Id AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId))))
        THROW 50064, N'Destinatarii trebuie să fie utilizatori activi ai firmei, cu adresă de email (cel puțin unul).', 1;

    BEGIN TRANSACTION;

    IF @Id IS NULL
    BEGIN
        INSERT core.ReportSchedule (CompanyId, ReportViewId, OwnerUserId, Frequency, RunTime, [DayOfWeek], [DayOfMonth], Format, SendOnlyIfRows, IsActive, NextRunAt)
        VALUES (@CompanyId, @ReportViewId, @UserId, @Frequency, @RunTime, @DayOfWeek, @DayOfMonth, @Format, @SendOnlyIfRows, @IsActive, @NextRunAt);
        SET @Id = CAST(SCOPE_IDENTITY() AS int);
    END
    ELSE
    BEGIN
        UPDATE core.ReportSchedule
        SET ReportViewId = @ReportViewId, Frequency = @Frequency, RunTime = @RunTime, [DayOfWeek] = @DayOfWeek, [DayOfMonth] = @DayOfMonth, Format = @Format,
            SendOnlyIfRows = @SendOnlyIfRows, IsActive = @IsActive, NextRunAt = @NextRunAt, ModifiedAt = SYSUTCDATETIME()
        WHERE Id = @Id AND (@RowVersion IS NULL OR RowVersion = @RowVersion);
        IF @@ROWCOUNT = 0
            THROW 50066, N'Programarea a fost modificată între timp. Reîncărcați-o.', 1;
        DELETE FROM core.ReportScheduleRecipient WHERE ScheduleId = @Id;
    END;

    INSERT core.ReportScheduleRecipient (ScheduleId, UserId) SELECT @Id, UserId FROM @Recipients;
    COMMIT TRANSACTION;
    SELECT @Id AS Id;
END;
