CREATE OR ALTER PROCEDURE sales.usp_SalesAgent_Save
    @CompanyId          int,
    @Id                 int = NULL,
    @Code               nvarchar(20),
    @Name               nvarchar(150),
    @UserId             int = NULL,
    @EmployeeId         int = NULL,
    @PartnerId          int = NULL,
    @AgentKind          tinyint,
    @ManagerAgentId     int = NULL,
    @DefaultWarehouseId int = NULL,
    @MaxDiscountPct     decimal(9,4) = NULL,
    @CommissionSchemeId int = NULL,
    @ValidFrom          date,
    @ValidTo            date = NULL,
    @IsActive           bit,
    @RowVersion         binary(8) = NULL,
    @ActorId            int
AS
BEGIN
    -- Un agent de vanzari al firmei (02.03, V1 3.7). Agentii interni au un utilizator activ cu acces in firma, agentul extern (4) un partener activ
    -- (52018); un utilizator e agent cel mult o data pe firma (52019); seful de echipa e alt agent al firmei, fara cicluri si cel mult 3 niveluri
    -- (52019); cod duplicat (52021); codul agentului folosit nu se schimba (52014); agent lipsa (52020); versiune diferita (52017).
    -- Angajatul si schema de comision sunt ale firmei (52018).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @AgentKind NOT BETWEEN 1 AND 4 OR (@ValidTo IS NOT NULL AND @ValidTo < @ValidFrom)
        THROW 52019, N'Felul agentului sau perioada nu sunt valide.', 1;

    IF @AgentKind <> 4 AND @UserId IS NULL
        THROW 52019, N'Agentul intern are un utilizator.', 1;
    IF @AgentKind = 4 AND @PartnerId IS NULL
        THROW 52019, N'Agentul extern comisionat are partenerul lui.', 1;

    IF @UserId IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM core.[User] AS u
        WHERE u.Id = @UserId AND u.IsActive = 1
          AND EXISTS (SELECT 1 FROM core.UserRoleAssignment AS a WHERE a.UserId = u.Id AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId)))
        THROW 52018, N'Utilizatorul nu există, este inactiv sau nu are acces în firmă.', 1;

    IF @PartnerId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1)
        THROW 52018, N'Partenerul agentului nu există sau este inactiv.', 1;

    IF @ManagerAgentId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.SalesAgent WHERE Id = @ManagerAgentId AND CompanyId = @CompanyId)
        THROW 52018, N'Șeful de echipă nu este agent al firmei.', 1;
    -- Referintele sunt ale firmei curente (SP-25; R115).
    IF @EmployeeId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Employee WHERE Id = @EmployeeId AND CompanyId = @CompanyId)
        THROW 52018, N'Angajatul nu aparține firmei.', 1;
    IF @CommissionSchemeId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.CommissionScheme WHERE Id = @CommissionSchemeId AND CompanyId = @CompanyId)
        THROW 52018, N'Schema de comision nu există în firmă.', 1;

    BEGIN TRANSACTION;

    IF EXISTS (SELECT 1 FROM sales.SalesAgent WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 52021, N'Există deja un agent cu acest cod în firmă.', 1;

    IF @UserId IS NOT NULL AND EXISTS (SELECT 1 FROM sales.SalesAgent WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND UserId = @UserId AND (@Id IS NULL OR Id <> @Id))
        THROW 52019, N'Utilizatorul este deja agent în firmă.', 1;

    IF @Id IS NOT NULL
    BEGIN
        DECLARE @OldCode nvarchar(20) = (SELECT Code FROM sales.SalesAgent WITH (UPDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
        IF @OldCode IS NULL
            THROW 52020, N'Agentul nu există în firmă.', 1;

        IF UPPER(@OldCode) <> UPPER(@Code)
           AND (EXISTS (SELECT 1 FROM sales.AgentPortfolio WHERE AgentId = @Id OR SubstituteAgentId = @Id) OR EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE SalesAgentId = @Id))
            THROW 52014, N'Agentul este folosit; codul lui nu se mai schimbă.', 1;
    END;

    -- Ierarhia: nivelul sefului (urcand) + inaltimea echipei agentului (coborand) <= 3; seful din echipa agentului ar face ciclu.
    IF @ManagerAgentId IS NOT NULL
    BEGIN
        DECLARE @ManagerLevel int, @Height int = 1, @Cycle bit = 0;
        WITH Up AS (
            SELECT Id, ManagerAgentId, 1 AS Level FROM sales.SalesAgent WHERE Id = @ManagerAgentId
            UNION ALL
            SELECT a.Id, a.ManagerAgentId, u.Level + 1 FROM sales.SalesAgent AS a JOIN Up AS u ON a.Id = u.ManagerAgentId WHERE u.Level < 10
        )
        SELECT @ManagerLevel = MAX(Level), @Cycle = MAX(CASE WHEN Id = @Id THEN 1 ELSE 0 END) FROM Up;

        IF @Id IS NOT NULL
            WITH Down AS (
                SELECT Id, 1 AS Level FROM sales.SalesAgent WHERE Id = @Id
                UNION ALL
                SELECT a.Id, d.Level + 1 FROM sales.SalesAgent AS a JOIN Down AS d ON a.ManagerAgentId = d.Id WHERE d.Level < 10
            )
            SELECT @Height = MAX(Level) FROM Down;

        IF @Cycle = 1
            THROW 52019, N'Agentul nu poate fi în propria echipă.', 1;
        IF @ManagerLevel + @Height > 3
            THROW 52019, N'Ierarhia agenților are cel mult 3 niveluri.', 1;
    END;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.SalesAgent (CompanyId, Code, Name, UserId, EmployeeId, PartnerId, AgentKind, ManagerAgentId, DefaultWarehouseId, MaxDiscountPct,
            CommissionSchemeId, ValidFrom, ValidTo, IsActive, CreatedBy)
        VALUES (@CompanyId, @Code, @Name, @UserId, @EmployeeId, @PartnerId, @AgentKind, @ManagerAgentId, @DefaultWarehouseId, @MaxDiscountPct,
            @CommissionSchemeId, @ValidFrom, @ValidTo, @IsActive, @ActorId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE sales.SalesAgent
        SET Code = @Code, Name = @Name, UserId = @UserId, EmployeeId = @EmployeeId, PartnerId = @PartnerId, AgentKind = @AgentKind,
            ManagerAgentId = @ManagerAgentId, DefaultWarehouseId = @DefaultWarehouseId, MaxDiscountPct = @MaxDiscountPct,
            CommissionSchemeId = @CommissionSchemeId, ValidFrom = @ValidFrom, ValidTo = @ValidTo, IsActive = @IsActive,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id AND CompanyId = @CompanyId AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 52017, N'Agentul a fost modificat de alt utilizator; reîncărcați datele.', 1;
    END;

    COMMIT TRANSACTION;

    SELECT Id, RowVersion FROM sales.SalesAgent WHERE Id = @Id AND CompanyId = @CompanyId;
END;
