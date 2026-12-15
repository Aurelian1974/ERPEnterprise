CREATE OR ALTER PROCEDURE core.usp_TransactionType_Save
    @Id                int = NULL,
    @CopiedFromId      int = NULL,
    @CompanyId         int = NULL,
    @Module            varchar(10),
    @DocumentType      varchar(40),
    @Behavior          varchar(60),
    @Code              nvarchar(20),
    @Name              nvarchar(150),
    @Mode              tinyint,
    @ConsumptionGroup  varchar(20) = NULL,
    @OverTolerancePct  decimal(9,4),
    @LimitsConsumption bit,
    @AllowManualLines  bit,
    @AllowCostCenter   bit,
    @PostingFlags      nvarchar(200) = NULL,
    @DefaultsJson      nvarchar(max) = NULL,
    @Description       nvarchar(1000) = NULL,
    @IsActive          bit,
    @SortOrder         int,
    @SourcesJson       nvarchar(max) = NULL,
    @RolesJson         nvarchar(max) = NULL,
    @UsedDocuments     int = 0,
    @RowVersion        binary(8) = NULL,
    @ContextCompanyId  int = 0,
    @UserId            int
AS
BEGIN
    -- O tranzactie proprie, creata prin copiere, sau modificarea uneia existente (02.01, 3.6.1 si 3.6.7; Achizitii A1 4.1).
    -- Comportamentul si tipul documentului nu se schimba dupa prima folosire (50047); @UsedDocuments e numarul documentelor modulelor
    -- create cu tranzactia (probele modulelor), la care se adauga legaturile din core.DocumentLink. Cel mult o tranzactie implicita
    -- pentru acelasi rol si tip de document, pe firme care se suprapun (50048). Cod unic pe (firma, tip document), fara diferenta de
    -- majuscule (50018). O tranzactie livrata isi schimba doar denumirea, descrierea, ordinea, activitatea si drepturile.
    -- @ContextCompanyId: firma din antet (0 = instalarea); tranzactia salvata si cea copiata sunt ale tuturor firmelor sau ale ei (50027).
    -- @SourcesJson: [{"type","isPrimary","level","measure","statuses":[..],"filter","required"}]; @RolesJson: [{"roleId","isDefault"}].
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 50028, N'core.usp_TransactionType_Save se apelează doar în tranzacție.', 1;

    IF @CompanyId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Company WHERE Id = @CompanyId AND IsActive = 1)
        THROW 50027, N'Firma nu există sau este inactivă.', 1;

    -- Salvarile pe acelasi tip de document se aseaza la rand: verificarea implicitei si a codului nu poate fi depasita de o salvare paralela.
    DECLARE @Lock nvarchar(255) = CONCAT(N'TXTYPE:', @DocumentType);
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock @Resource = @Lock, @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 10000;
    -- sp_getapplock anunta expirarea si deadlock-ul prin codul de retur, nu prin eroare: fara verificare salvarea ar continua neserializata.
    IF @LockResult < 0
        THROW 50006, N'Tranzacțiile acestui tip de document se salvează acum de altă operație. Reîncercați peste câteva secunde.', 1;

    DECLARE @IsSystem bit = 0;

    IF @Id IS NULL
    BEGIN
        IF @CopiedFromId IS NULL OR NOT EXISTS (SELECT 1 FROM core.TransactionType WHERE Id = @CopiedFromId
                                                AND (@ContextCompanyId = 0 OR CompanyId IS NULL OR CompanyId = @ContextCompanyId))
            THROW 50027, N'Tranzacția se creează prin copierea uneia existente.', 1;
    END
    ELSE
    BEGIN
        DECLARE @OldBehavior varchar(60), @OldDocumentType varchar(40), @OldRowVersion binary(8);
        SELECT @OldBehavior = Behavior, @OldDocumentType = DocumentType, @IsSystem = IsSystem, @OldRowVersion = RowVersion
        FROM core.TransactionType WITH (UPDLOCK, HOLDLOCK)
        WHERE Id = @Id AND (@ContextCompanyId = 0 OR CompanyId IS NULL OR CompanyId = @ContextCompanyId);
        IF @OldBehavior IS NULL
            THROW 50027, N'Tranzacția nu există.', 1;
        IF @OldRowVersion <> @RowVersion
            THROW 50006, N'Tranzacția a fost modificată de alt utilizator; reîncărcați datele.', 1;

        -- Folosita: documentele modulelor (probele) sau legaturile din Nucleu.
        -- O tranzactie livrata nu-si schimba niciodata comportamentul.
        IF (@Behavior <> @OldBehavior OR @DocumentType <> @OldDocumentType)
           AND (@IsSystem = 1 OR @UsedDocuments > 0 OR EXISTS (SELECT 1 FROM core.DocumentLink WHERE TransactionTypeId = @Id))
            THROW 50047, N'Tranzacția a fost folosită: comportamentul și tipul documentului nu se mai schimbă.', 1;

        IF @IsSystem = 1
        BEGIN
            -- Tranzactia livrata: restul vine din ea insasi, nu din cerere.
            SELECT @CompanyId = CompanyId, @Module = Module, @DocumentType = DocumentType, @Behavior = Behavior, @Code = Code, @Mode = Mode,
                   @ConsumptionGroup = ConsumptionGroup, @OverTolerancePct = OverTolerancePct, @LimitsConsumption = LimitsConsumption,
                   @AllowManualLines = AllowManualLines, @AllowCostCenter = AllowCostCenter, @PostingFlags = PostingFlags,
                   @DefaultsJson = DefaultsJson
            FROM core.TransactionType WHERE Id = @Id;
        END;
    END;

    IF EXISTS (SELECT 1 FROM core.TransactionType
               WHERE DocumentType = @DocumentType AND UPPER(Code) = UPPER(@Code) AND ISNULL(CompanyId, 0) = ISNULL(@CompanyId, 0)
                 AND (@Id IS NULL OR Id <> @Id))
        THROW 50018, N'Codul tranzacției există deja pentru acest tip de document.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO core.TransactionType (CompanyId, Module, DocumentType, Behavior, Code, Name, Mode, ConsumptionGroup, OverTolerancePct,
            LimitsConsumption, AllowManualLines, AllowCostCenter, PostingFlags, DefaultsJson, Description, IsSystem, IsActive, SortOrder,
            CopiedFromId, CreatedBy)
        VALUES (@CompanyId, @Module, @DocumentType, @Behavior, @Code, @Name, @Mode, @ConsumptionGroup, @OverTolerancePct,
            @LimitsConsumption, @AllowManualLines, @AllowCostCenter, @PostingFlags, @DefaultsJson, @Description, 0, @IsActive, @SortOrder,
            @CopiedFromId, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE core.TransactionType
        SET CompanyId = @CompanyId, Module = @Module, DocumentType = @DocumentType, Behavior = @Behavior, Code = @Code, Name = @Name,
            Mode = @Mode, ConsumptionGroup = @ConsumptionGroup, OverTolerancePct = @OverTolerancePct, LimitsConsumption = @LimitsConsumption,
            AllowManualLines = @AllowManualLines, AllowCostCenter = @AllowCostCenter, PostingFlags = @PostingFlags, DefaultsJson = @DefaultsJson,
            Description = @Description, IsActive = @IsActive, SortOrder = @SortOrder, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END;

    -- Sursele (din comportament, cu starile restranse); la o tranzactie livrata raman cele din baza.
    IF @IsSystem = 0 AND @SourcesJson IS NOT NULL
    BEGIN
        DELETE FROM core.TransactionTypeSource WHERE TransactionTypeId = @Id;
        INSERT INTO core.TransactionTypeSource (TransactionTypeId, SourceDocumentType, IsPrimary, [Level], Measure, AllowedStatuses, FilterCode, IsRequired)
        SELECT @Id, j.[type], j.isPrimary, j.[level], j.measure, j.statuses, NULLIF(j.filter, ''), j.required
        FROM OPENJSON(@SourcesJson) WITH (
            [type] varchar(40) '$.type', isPrimary bit '$.isPrimary', [level] tinyint '$.level', measure tinyint '$.measure',
            statuses nvarchar(max) '$.statuses' AS JSON, filter varchar(40) '$.filter', required bit '$.required') AS j;
    END;

    -- Drepturile pe roluri: setul complet.
    DELETE FROM core.TransactionTypeRole WHERE TransactionTypeId = @Id;
    INSERT INTO core.TransactionTypeRole (TransactionTypeId, RoleId, IsDefault, CreatedBy)
    SELECT @Id, j.roleId, MAX(CAST(j.isDefault AS int)), @UserId
    FROM OPENJSON(ISNULL(@RolesJson, N'[]')) WITH (roleId int '$.roleId', isDefault bit '$.isDefault') AS j
    JOIN core.Role AS r ON r.Id = j.roleId
    GROUP BY j.roleId;

    IF @IsActive = 1 AND EXISTS (
        SELECT 1
        FROM core.TransactionTypeRole AS mine
        JOIN core.TransactionTypeRole AS other ON other.RoleId = mine.RoleId AND other.IsDefault = 1 AND other.TransactionTypeId <> mine.TransactionTypeId
        JOIN core.TransactionType AS ot ON ot.Id = other.TransactionTypeId AND ot.DocumentType = @DocumentType AND ot.IsActive = 1
        WHERE mine.TransactionTypeId = @Id AND mine.IsDefault = 1
          AND (ot.CompanyId IS NULL OR @CompanyId IS NULL OR ot.CompanyId = @CompanyId))
        THROW 50048, N'Rolul are deja o altă tranzacție implicită pentru acest tip de document.', 1;

    SELECT Id, RowVersion FROM core.TransactionType WHERE Id = @Id;
END;
