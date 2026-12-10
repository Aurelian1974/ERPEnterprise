CREATE OR ALTER PROCEDURE fa.usp_FixedAssetNomenclature_Save
    @Kind            varchar(10),
    @Id              int = NULL,
    @Code            varchar(20),
    @Name            nvarchar(100),
    @ReasonKind      tinyint = NULL,
    @IntakeBehavior  varchar(60) = NULL,
    @Flag            bit,
    @IsActive        bit,
    @RowVersion      binary(8) = NULL,
    @UserId          int,
    @CompanyId       int = NULL
AS
BEGIN
    -- Un motiv, un mod de obtinere, o stare fizica (02.15 M1 3.10) sau o gestiune a firmei (CUSTODY, M4.1b). La valorile livrate codul ramane cel
    -- livrat; codul e unic (65017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Current binary(8), @IsSystem bit;

    IF @Kind = 'REASON'
    BEGIN
        IF EXISTS (SELECT 1 FROM fa.AssetReason WITH (UPDLOCK, HOLDLOCK) WHERE Kind = @ReasonKind AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
            THROW 65017, N'Există deja un motiv cu acest cod.', 1;
        IF @Id IS NULL
        BEGIN
            INSERT INTO fa.AssetReason (Kind, Code, Name, RequiresAttachment, IsActive, CreatedBy) VALUES (@ReasonKind, @Code, @Name, @Flag, @IsActive, @UserId);
            SET @Id = CAST(SCOPE_IDENTITY() AS int);
        END
        ELSE
        BEGIN
            SELECT @Current = RowVersion, @IsSystem = IsSystem FROM fa.AssetReason WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id;
            IF @Current IS NULL THROW 65015, N'Motivul nu există.', 1;
            IF @Current <> @RowVersion THROW 65016, N'Motivul a fost modificat de alt utilizator.', 1;
            UPDATE fa.AssetReason
            SET Code = CASE WHEN IsSystem = 1 THEN Code ELSE @Code END, Kind = CASE WHEN IsSystem = 1 THEN Kind ELSE @ReasonKind END, Name = @Name,
                RequiresAttachment = @Flag, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE Id = @Id;
        END;
        SELECT Id, RowVersion FROM fa.AssetReason WHERE Id = @Id;
    END
    ELSE IF @Kind = 'MODE'
    BEGIN
        IF EXISTS (SELECT 1 FROM fa.AcquisitionMode WITH (UPDLOCK, HOLDLOCK) WHERE CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
            THROW 65017, N'Există deja un mod de obținere cu acest cod.', 1;
        IF @Id IS NULL
        BEGIN
            INSERT INTO fa.AcquisitionMode (Code, Name, IntakeBehavior, IsActive, CreatedBy) VALUES (@Code, @Name, @IntakeBehavior, @IsActive, @UserId);
            SET @Id = CAST(SCOPE_IDENTITY() AS int);
        END
        ELSE
        BEGIN
            SELECT @Current = RowVersion FROM fa.AcquisitionMode WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id;
            IF @Current IS NULL THROW 65015, N'Modul de obținere nu există.', 1;
            IF @Current <> @RowVersion THROW 65016, N'Modul de obținere a fost modificat de alt utilizator.', 1;
            -- La modurile livrate si comportamentul de intrare ramane cel livrat.
            UPDATE fa.AcquisitionMode
            SET Code = CASE WHEN IsSystem = 1 THEN Code ELSE @Code END, IntakeBehavior = CASE WHEN IsSystem = 1 THEN IntakeBehavior ELSE @IntakeBehavior END,
                Name = @Name, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE Id = @Id;
        END;
        SELECT Id, RowVersion FROM fa.AcquisitionMode WHERE Id = @Id;
    END
    ELSE IF @Kind = 'CUSTODY'
    BEGIN
        IF EXISTS (SELECT 1 FROM fa.AssetCustody WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
            THROW 65017, N'Există deja o gestiune cu acest cod.', 1;
        IF @Id IS NULL
        BEGIN
            INSERT INTO fa.AssetCustody (CompanyId, Code, Name, IsActive, CreatedBy) VALUES (@CompanyId, @Code, @Name, @IsActive, @UserId);
            SET @Id = CAST(SCOPE_IDENTITY() AS int);
        END
        ELSE
        BEGIN
            SELECT @Current = RowVersion FROM fa.AssetCustody WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
            IF @Current IS NULL THROW 65015, N'Gestiunea nu există.', 1;
            IF @Current <> @RowVersion THROW 65016, N'Gestiunea a fost modificată de alt utilizator.', 1;
            -- Codul e segmentul analiticului (21x.loc.gestiune): schimbat dupa contari, notele noi merg pe alt analitic.
            UPDATE fa.AssetCustody
            SET Code = @Code, Name = @Name, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE Id = @Id;
        END;
        SELECT Id, RowVersion FROM fa.AssetCustody WHERE Id = @Id;
    END
    ELSE
    BEGIN
        IF EXISTS (SELECT 1 FROM fa.AssetCondition WITH (UPDLOCK, HOLDLOCK) WHERE CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
            THROW 65017, N'Există deja o stare fizică cu acest cod.', 1;
        IF @Id IS NULL
        BEGIN
            INSERT INTO fa.AssetCondition (Code, Name, SuggestsImpairment, IsActive, CreatedBy) VALUES (@Code, @Name, @Flag, @IsActive, @UserId);
            SET @Id = CAST(SCOPE_IDENTITY() AS int);
        END
        ELSE
        BEGIN
            SELECT @Current = RowVersion FROM fa.AssetCondition WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id;
            IF @Current IS NULL THROW 65015, N'Starea fizică nu există.', 1;
            IF @Current <> @RowVersion THROW 65016, N'Starea fizică a fost modificată de alt utilizator.', 1;
            UPDATE fa.AssetCondition
            SET Code = CASE WHEN IsSystem = 1 THEN Code ELSE @Code END, Name = @Name, SuggestsImpairment = @Flag, IsActive = @IsActive,
                ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE Id = @Id;
        END;
        SELECT Id, RowVersion FROM fa.AssetCondition WHERE Id = @Id;
    END;
END;
