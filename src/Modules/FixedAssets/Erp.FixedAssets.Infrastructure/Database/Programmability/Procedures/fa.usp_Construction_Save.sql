CREATE OR ALTER PROCEDURE fa.usp_Construction_Save
    @CompanyId               int,
    @UserId                  int,
    @Id                      bigint = NULL,
    @TransactionTypeId       int,
    @Number                  nvarchar(30) = NULL,
    @Name                    nvarchar(200),
    @StartDate               date,
    @AssetGroupId            int,
    @ProjectId               int,
    @TargetAssetGroupId      int = NULL,
    @TargetClassificationId  int = NULL,
    @Budget                  decimal(19,2) = NULL,
    @Notes                   nvarchar(1000) = NULL,
    @RowVersion              binary(8) = NULL
AS
BEGIN
    -- Investitia in curs (02.15 M2 3.5, pasul M2.5a): creata activa, cu numarul din seria INC (@Number, alocat de apelant in aceeasi tranzactie), sau modificata.
    -- Grupa si proiectul se schimba doar fara costuri (65120); grupa e de investitii (Nature 4) a firmei, proiectul o valoare PROJECT a firmei, grupa tinta una
    -- care primeste mijloace fixe (65121). Investitia decontata sau anulata nu se mai modifica (65120).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM fa.AssetGroup WHERE Id = @AssetGroupId AND CompanyId = @CompanyId AND Nature = 4 AND IsActive = 1)
        THROW 65121, N'Grupa investiției trebuie să fie o grupă activă de investiții în curs a firmei.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE Id = @ProjectId AND CompanyId = @CompanyId AND DimensionType = 'PROJECT' AND IsActive = 1)
        THROW 65121, N'Proiectul investiției nu există sau este inactiv în firma curentă.', 1;
    IF @TargetAssetGroupId IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM fa.AssetGroup WHERE Id = @TargetAssetGroupId AND CompanyId = @CompanyId AND Nature IN (1, 2, 3) AND IsActive = 1)
        THROW 65121, N'Grupa propusă a bunului final trebuie să fie o grupă activă de mijloace fixe a firmei.', 1;
    IF @TargetClassificationId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fa.AssetClassification WHERE Id = @TargetClassificationId)
        THROW 65015, N'Clasa propusă nu există în catalog.', 1;

    IF @Id IS NULL
    BEGIN
        IF @Number IS NULL
            THROW 65121, N'Investiția nouă primește numărul din seria INC.', 1;
        INSERT INTO fa.ConstructionInProgress (CompanyId, TransactionTypeId, Number, Name, StartDate, AssetGroupId, ProjectId, TargetAssetGroupId,
            TargetClassificationId, Budget, Notes, CreatedBy)
        VALUES (@CompanyId, @TransactionTypeId, @Number, @Name, @StartDate, @AssetGroupId, @ProjectId, @TargetAssetGroupId, @TargetClassificationId, @Budget,
            @Notes, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Status tinyint, @Current binary(8), @Group int, @Project int;
        SELECT @Status = Status, @Current = RowVersion, @Group = AssetGroupId, @Project = ProjectId
        FROM fa.ConstructionInProgress WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 65015, N'Investiția nu există în firma curentă.', 1;
        IF @Status NOT IN (1, 2)
            THROW 65120, N'Investiția decontată sau anulată nu se mai modifică.', 1;
        IF @Current <> @RowVersion
            THROW 65016, N'Investiția a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;
        IF (@Group <> @AssetGroupId OR @Project <> @ProjectId) AND EXISTS (SELECT 1 FROM fa.ConstructionCost WHERE ConstructionId = @Id AND Status = 2)
            THROW 65120, N'Grupa și proiectul investiției nu se schimbă după primul cost.', 1;

        UPDATE fa.ConstructionInProgress
        SET Name = @Name, StartDate = @StartDate, AssetGroupId = @AssetGroupId, ProjectId = @ProjectId, TargetAssetGroupId = @TargetAssetGroupId,
            TargetClassificationId = @TargetClassificationId, Budget = @Budget, Notes = @Notes, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END;

    SELECT Id, RowVersion FROM fa.ConstructionInProgress WHERE Id = @Id;
END;
