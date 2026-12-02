CREATE OR ALTER PROCEDURE purch.usp_BuyerAssignment_Save
    @Id               int = NULL,
    @CompanyId        int,
    @UserId           int,
    @PartnerId        int = NULL,
    @ItemGroupId      int = NULL,
    @IsPrimary        bit,
    @SubstituteUserId int = NULL,
    @ValidFrom        date = NULL,
    @ValidTo          date = NULL,
    @RowVersion       binary(8) = NULL,
    @ActorId          int
AS
BEGIN
    -- Achizitorul responsabil (02.04, A1 3.8): exact unul din furnizor si grupa de articole (53011); utilizatorul si inlocuitorul au rolul Achizitor
    -- sau Sef achizitii in firma (53011); furnizorul are rolul de furnizor (53002); cel mult un responsabil principal pe furnizor si pe grupa (53012);
    -- versiune diferita (53014); randul lipseste (53013); referinta inexistenta (53015).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF (@PartnerId IS NULL AND @ItemGroupId IS NULL) OR (@PartnerId IS NOT NULL AND @ItemGroupId IS NOT NULL)
        THROW 53011, N'Alegeți exact unul: furnizorul sau grupa de articole.', 1;

    IF @ValidFrom IS NOT NULL AND @ValidTo IS NOT NULL AND @ValidTo < @ValidFrom
        THROW 53011, N'Sfârșitul perioadei nu poate fi înaintea începutului.', 1;

    IF @SubstituteUserId = @UserId
        THROW 53011, N'Înlocuitorul trebuie să fie altcineva decât achizitorul.', 1;

    IF NOT EXISTS (SELECT 1 FROM core.[User] WHERE Id = @UserId AND IsActive = 1)
        THROW 53015, N'Achizitorul nu există sau este inactiv.', 1;

    IF @SubstituteUserId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.[User] WHERE Id = @SubstituteUserId AND IsActive = 1)
        THROW 53015, N'Înlocuitorul nu există sau este inactiv.', 1;

    IF NOT EXISTS (
        SELECT 1
        FROM core.UserRoleAssignment AS a
        JOIN core.Role AS r ON r.Id = a.RoleId
        WHERE a.UserId = @UserId AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId) AND r.Code IN (N'ACHIZITOR', N'SEF_ACHIZITII'))
        THROW 53011, N'Utilizatorul nu are rolul Achizitor sau Șef achiziții în firmă.', 1;

    -- Inlocuitorul preia lucrul achizitorului (referatele, notificarile), deci are aceleasi roluri in firma.
    IF @SubstituteUserId IS NOT NULL AND NOT EXISTS (
        SELECT 1
        FROM core.UserRoleAssignment AS a
        JOIN core.Role AS r ON r.Id = a.RoleId
        WHERE a.UserId = @SubstituteUserId AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId) AND r.Code IN (N'ACHIZITOR', N'SEF_ACHIZITII'))
        THROW 53011, N'Înlocuitorul nu are rolul Achizitor sau Șef achiziții în firmă.', 1;

    IF @PartnerId IS NOT NULL
    BEGIN
        DECLARE @IsSupplier bit = (SELECT IsSupplier FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
        IF @IsSupplier IS NULL
            THROW 53015, N'Furnizorul nu există sau este inactiv.', 1;
        IF @IsSupplier = 0
            THROW 53002, N'Partenerul nu are rolul de furnizor.', 1;
    END;

    IF @ItemGroupId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ItemGroup WHERE Id = @ItemGroupId AND IsActive = 1)
        THROW 53015, N'Grupa de articole nu există sau este inactivă.', 1;

    IF @IsPrimary = 1 AND EXISTS (
        SELECT 1 FROM purch.BuyerAssignment WITH (UPDLOCK, HOLDLOCK)
        WHERE CompanyId = @CompanyId AND IsPrimary = 1 AND (@Id IS NULL OR Id <> @Id)
          AND ((@PartnerId IS NOT NULL AND PartnerId = @PartnerId) OR (@ItemGroupId IS NOT NULL AND ItemGroupId = @ItemGroupId)))
        THROW 53012, N'Există deja un responsabil principal pentru acest furnizor sau această grupă.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO purch.BuyerAssignment (CompanyId, UserId, PartnerId, ItemGroupId, IsPrimary, SubstituteUserId, ValidFrom, ValidTo, CreatedBy)
        VALUES (@CompanyId, @UserId, @PartnerId, @ItemGroupId, @IsPrimary, @SubstituteUserId, @ValidFrom, @ValidTo, @ActorId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM purch.BuyerAssignment WHERE Id = @Id AND CompanyId = @CompanyId)
            THROW 53013, N'Alocarea achizitorului nu există.', 1;

        UPDATE purch.BuyerAssignment
        SET UserId = @UserId, PartnerId = @PartnerId, ItemGroupId = @ItemGroupId, IsPrimary = @IsPrimary, SubstituteUserId = @SubstituteUserId,
            ValidFrom = @ValidFrom, ValidTo = @ValidTo, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id AND CompanyId = @CompanyId AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 53014, N'Alocarea a fost modificată de alt utilizator; reîncărcați datele.', 1;
    END;

    SELECT Id, RowVersion FROM purch.BuyerAssignment WHERE Id = @Id;
END;
