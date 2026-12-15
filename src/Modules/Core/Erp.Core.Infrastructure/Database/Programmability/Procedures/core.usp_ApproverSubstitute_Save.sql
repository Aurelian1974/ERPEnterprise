CREATE OR ALTER PROCEDURE core.usp_ApproverSubstitute_Save
    @CompanyId        int,
    @ActorId          int,
    @Id               int = NULL,
    @UserId           int,
    @SubstituteUserId int,
    @ValidFrom        date,
    @ValidTo          date,
    @Reason           nvarchar(200) = NULL,
    @RowVersion       varbinary(8) = NULL
AS
BEGIN
    -- Creeaza sau modifica un inlocuitor pe perioada (02.01, 3.4; A2). 50067: inlocuitul sau inlocuitorul nu e utilizator activ al firmei, sau sunt aceiasi;
    -- 50068: perioada se suprapune cu alta a aceleiasi perechi; 50069: inlocuirea nu exista; 50070: versiune depasita. Dreptul actorului de a gestiona
    -- inlocuitorii altcuiva se verifica in aplicatie.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date);
    IF @UserId = @SubstituteUserId OR @ValidTo < @ValidFrom
        THROW 50067, N'Inlocuitorul trebuie să fie alt utilizator, iar perioada are început și sfârșit în ordine.', 1;

    IF EXISTS (SELECT 1 FROM (VALUES (@UserId), (@SubstituteUserId)) AS v (Id)
               WHERE NOT EXISTS (SELECT 1 FROM core.[User] AS u
                                 WHERE u.Id = v.Id AND u.IsActive = 1 AND (u.ValidUntil IS NULL OR u.ValidUntil >= @Today)
                                   AND EXISTS (SELECT 1 FROM core.UserRoleAssignment AS a WHERE a.UserId = u.Id AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId))))
        THROW 50067, N'Aprobatorul și înlocuitorul trebuie să fie utilizatori activi ai firmei.', 1;

    IF @Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ApproverSubstitute WHERE Id = @Id AND CompanyId = @CompanyId)
        THROW 50069, N'Înlocuirea nu există.', 1;

    IF EXISTS (SELECT 1 FROM core.ApproverSubstitute
               WHERE CompanyId = @CompanyId AND UserId = @UserId AND SubstituteUserId = @SubstituteUserId AND (@Id IS NULL OR Id <> @Id)
                 AND ValidFrom <= @ValidTo AND ValidTo >= @ValidFrom)
        THROW 50068, N'Aceeași înlocuire există deja pe o perioadă care se suprapune.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT core.ApproverSubstitute (CompanyId, UserId, SubstituteUserId, ValidFrom, ValidTo, Reason, CreatedBy)
        VALUES (@CompanyId, @UserId, @SubstituteUserId, @ValidFrom, @ValidTo, NULLIF(LTRIM(RTRIM(@Reason)), N''), @ActorId);
        SET @Id = CAST(SCOPE_IDENTITY() AS int);
    END
    ELSE
    BEGIN
        UPDATE core.ApproverSubstitute
        SET UserId = @UserId, SubstituteUserId = @SubstituteUserId, ValidFrom = @ValidFrom, ValidTo = @ValidTo, Reason = NULLIF(LTRIM(RTRIM(@Reason)), N''),
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id AND (@RowVersion IS NULL OR RowVersion = @RowVersion);
        IF @@ROWCOUNT = 0
            THROW 50070, N'Înlocuirea a fost modificată între timp. Reîncărcați-o.', 1;
    END;

    SELECT @Id AS Id;
END;
