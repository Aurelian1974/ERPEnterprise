CREATE OR ALTER PROCEDURE sales.usp_SalesZone_Save
    @CompanyId    int,
    @Id           int = NULL,
    @Code         nvarchar(20),
    @Name         nvarchar(100),
    @ParentZoneId int = NULL,
    @CountyCode   nvarchar(3) = NULL,
    @IsActive     bit,
    @RowVersion   binary(8) = NULL,
    @UserId       int
AS
BEGIN
    -- O zona comerciala (02.03, V1 3.7). Parintele e o zona a firmei, fara cicluri, cel mult 3 niveluri cu tot subarborele zonei (52019);
    -- judetul exista (52018); cod duplicat in firma (52021); codul unei zone folosite nu se schimba (52014); zona lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @CountyCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.County WHERE Code = @CountyCode AND IsActive = 1)
        THROW 52018, N'Județul nu există sau este inactiv.', 1;

    IF @ParentZoneId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.SalesZone WHERE Id = @ParentZoneId AND CompanyId = @CompanyId)
        THROW 52018, N'Zona părinte nu există în firmă.', 1;

    BEGIN TRANSACTION;

    IF EXISTS (SELECT 1 FROM sales.SalesZone WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 52021, N'Există deja o zonă cu acest cod în firmă.', 1;

    IF @Id IS NOT NULL
    BEGIN
        DECLARE @OldCode nvarchar(20) = (SELECT Code FROM sales.SalesZone WITH (UPDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
        IF @OldCode IS NULL
            THROW 52020, N'Zona nu există în firmă.', 1;

        IF UPPER(@OldCode) <> UPPER(@Code)
           AND (EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE SalesZoneId = @Id) OR EXISTS (SELECT 1 FROM sales.CustomerDeliveryPoint WHERE SalesZoneId = @Id)
                OR EXISTS (SELECT 1 FROM sales.AgentPortfolio WHERE SalesZoneId = @Id))
            THROW 52014, N'Zona este folosită; codul ei nu se mai schimbă.', 1;
    END;

    -- Adancimea: nivelul parintelui (urcand) + inaltimea subarborelui zonei (coborand) <= 3; un parinte din subarborele zonei ar face ciclu.
    DECLARE @ParentLevel int = 0, @Height int = 1;
    IF @ParentZoneId IS NOT NULL
    BEGIN
        WITH Up AS (
            SELECT Id, ParentZoneId, 1 AS Level FROM sales.SalesZone WHERE Id = @ParentZoneId
            UNION ALL
            SELECT z.Id, z.ParentZoneId, u.Level + 1 FROM sales.SalesZone AS z JOIN Up AS u ON z.Id = u.ParentZoneId WHERE u.Level < 10
        )
        SELECT @ParentLevel = MAX(Level) FROM Up;

        IF @Id IS NOT NULL
        BEGIN
            DECLARE @Cycle bit = 0;
            WITH Down AS (
                SELECT Id, 1 AS Level FROM sales.SalesZone WHERE Id = @Id
                UNION ALL
                SELECT z.Id, d.Level + 1 FROM sales.SalesZone AS z JOIN Down AS d ON z.ParentZoneId = d.Id WHERE d.Level < 10
            )
            SELECT @Height = MAX(Level), @Cycle = MAX(CASE WHEN Id = @ParentZoneId THEN 1 ELSE 0 END) FROM Down;

            IF @Cycle = 1
                THROW 52019, N'Zona nu poate fi sub ea însăși sau sub o zonă din subordinea ei.', 1;
        END;

        IF @ParentLevel + @Height > 3
            THROW 52019, N'Zonele au cel mult 3 niveluri (regiune, județ, sector sau traseu).', 1;
    END;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.SalesZone (CompanyId, Code, Name, ParentZoneId, CountyCode, IsActive, CreatedBy)
        VALUES (@CompanyId, @Code, @Name, @ParentZoneId, @CountyCode, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE sales.SalesZone
        SET Code = @Code, Name = @Name, ParentZoneId = @ParentZoneId, CountyCode = @CountyCode, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 52017, N'Zona a fost modificată de alt utilizator; reîncărcați datele.', 1;
    END;

    COMMIT TRANSACTION;

    SELECT Id, RowVersion FROM sales.SalesZone WHERE Id = @Id;
END;
