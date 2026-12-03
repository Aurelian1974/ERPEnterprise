CREATE OR ALTER PROCEDURE sales.usp_AgentPortfolio_Save
    @CompanyId         int,
    @Id                int = NULL,
    @AgentId           int,
    @PartnerId         int = NULL,
    @SalesZoneId       int = NULL,
    @CustomerGroupId   int = NULL,
    @IsPrimary         bit,
    @SubstituteAgentId int = NULL,
    @SubstituteFrom    date = NULL,
    @SubstituteTo      date = NULL,
    @ValidFrom         date,
    @ValidTo           date = NULL,
    @RowVersion        binary(8) = NULL,
    @Today             date,
    @ActorId           int
AS
BEGIN
    -- Un rand de portofoliu (02.03, V1 3.7): agentul si exact unul dintre client, zona sau grupa (52019). Agentii sunt ai firmei (52018); clientul
    -- trebuie sa aiba rolul de client (52001); cel mult un principal pe client, zona si grupa in aceeasi perioada (52010); rand lipsa (52020);
    -- versiune diferita (52017). Pe randurile clientului, agentul principal se copiaza in conditiile clientului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF (CASE WHEN @PartnerId IS NULL THEN 0 ELSE 1 END) + (CASE WHEN @SalesZoneId IS NULL THEN 0 ELSE 1 END)
       + (CASE WHEN @CustomerGroupId IS NULL THEN 0 ELSE 1 END) <> 1
        THROW 52019, N'Portofoliul se leagă de exact un client, o zonă sau o grupă.', 1;

    IF (@ValidTo IS NOT NULL AND @ValidTo < @ValidFrom)
       OR (@SubstituteAgentId IS NULL AND (@SubstituteFrom IS NOT NULL OR @SubstituteTo IS NOT NULL))
       OR (@SubstituteAgentId IS NOT NULL AND (@SubstituteFrom IS NULL OR @SubstituteTo IS NULL OR @SubstituteTo < @SubstituteFrom OR @SubstituteAgentId = @AgentId))
        THROW 52019, N'Perioada sau înlocuitorul nu sunt valide.', 1;

    IF NOT EXISTS (SELECT 1 FROM sales.SalesAgent WHERE Id = @AgentId AND CompanyId = @CompanyId)
       OR (@SubstituteAgentId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.SalesAgent WHERE Id = @SubstituteAgentId AND CompanyId = @CompanyId))
        THROW 52018, N'Agentul sau înlocuitorul nu sunt agenți ai firmei.', 1;

    IF @PartnerId IS NOT NULL
    BEGIN
        DECLARE @IsCustomer bit = (SELECT IsCustomer FROM core.Partner WHERE Id = @PartnerId);
        IF @IsCustomer IS NULL
            THROW 52018, N'Clientul nu există.', 1;
        IF @IsCustomer = 0
            THROW 52001, N'Partenerul nu are rolul de client.', 1;
    END;

    IF @SalesZoneId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.SalesZone WHERE Id = @SalesZoneId AND CompanyId = @CompanyId)
        THROW 52018, N'Zona nu există în firmă.', 1;
    IF @CustomerGroupId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.CustomerGroup WHERE Id = @CustomerGroupId)
        THROW 52018, N'Grupa comercială nu există.', 1;

    BEGIN TRANSACTION;

    IF @IsPrimary = 1 AND EXISTS (
        SELECT 1 FROM sales.AgentPortfolio WITH (UPDLOCK, HOLDLOCK)
        WHERE CompanyId = @CompanyId AND IsPrimary = 1 AND (@Id IS NULL OR Id <> @Id)
          AND (PartnerId = @PartnerId OR SalesZoneId = @SalesZoneId OR CustomerGroupId = @CustomerGroupId)
          AND ValidFrom <= ISNULL(@ValidTo, '9999-12-31') AND ISNULL(ValidTo, '9999-12-31') >= @ValidFrom)
        THROW 52010, N'Există deja un agent principal în aceeași perioadă; închideți întâi rândul lui.', 1;

    DECLARE @OldPartnerId int;
    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.AgentPortfolio (CompanyId, AgentId, PartnerId, SalesZoneId, CustomerGroupId, IsPrimary, SubstituteAgentId, SubstituteFrom, SubstituteTo,
            ValidFrom, ValidTo, CreatedBy)
        VALUES (@CompanyId, @AgentId, @PartnerId, @SalesZoneId, @CustomerGroupId, @IsPrimary, @SubstituteAgentId, @SubstituteFrom, @SubstituteTo,
            @ValidFrom, @ValidTo, @ActorId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        SET @OldPartnerId = (SELECT PartnerId FROM sales.AgentPortfolio WHERE Id = @Id AND CompanyId = @CompanyId);
        IF NOT EXISTS (SELECT 1 FROM sales.AgentPortfolio WHERE Id = @Id AND CompanyId = @CompanyId)
            THROW 52020, N'Rândul de portofoliu nu există în firmă.', 1;

        UPDATE sales.AgentPortfolio
        SET AgentId = @AgentId, PartnerId = @PartnerId, SalesZoneId = @SalesZoneId, CustomerGroupId = @CustomerGroupId, IsPrimary = @IsPrimary,
            SubstituteAgentId = @SubstituteAgentId, SubstituteFrom = @SubstituteFrom, SubstituteTo = @SubstituteTo, ValidFrom = @ValidFrom, ValidTo = @ValidTo,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 52017, N'Rândul de portofoliu a fost modificat de alt utilizator; reîncărcați datele.', 1;
    END;

    IF @PartnerId IS NOT NULL
        EXEC sales.usp_AgentPortfolio_SyncTerms @CompanyId = @CompanyId, @PartnerId = @PartnerId, @Today = @Today, @ActorId = @ActorId;
    IF @OldPartnerId IS NOT NULL AND (@PartnerId IS NULL OR @OldPartnerId <> @PartnerId)
        EXEC sales.usp_AgentPortfolio_SyncTerms @CompanyId = @CompanyId, @PartnerId = @OldPartnerId, @Today = @Today, @ActorId = @ActorId;

    COMMIT TRANSACTION;

    SELECT Id, RowVersion FROM sales.AgentPortfolio WHERE Id = @Id;
END;
