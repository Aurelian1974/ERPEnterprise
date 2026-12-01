CREATE OR ALTER PROCEDURE inv.usp_ConfusableGroup_Save
    @CompanyId    int,
    @Id           int = NULL,
    @Code         nvarchar(20),
    @Name         nvarchar(200),
    @DecisionNo   nvarchar(40) = NULL,
    @DecisionDate date = NULL,
    @ValidFrom    date,
    @ValidTo      date = NULL,
    @Variants     inv.IdList READONLY,
    @RowVersion   binary(8) = NULL,
    @UserId       int
AS
BEGIN
    -- O grupa de sortimente confundabile (02.05, S6 3.6), aprobata prin decizie, cu cel putin doua articole (54658). Codul exista: 54668.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF (SELECT COUNT(*) FROM @Variants) < 2
        THROW 54658, N'Grupa de confuzie are cel puțin două articole.', 1;
    IF EXISTS (SELECT 1 FROM @Variants AS v LEFT JOIN core.ItemVariant AS iv ON iv.Id = v.Id WHERE iv.Id IS NULL)
        THROW 54018, N'Un articol al grupei nu există.', 1;
    IF EXISTS (SELECT 1 FROM inv.ConfusableGroup WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND Code = @Code AND (@Id IS NULL OR Id <> @Id))
        THROW 54668, N'Există deja o grupă de confuzie cu acest cod.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO inv.ConfusableGroup (CompanyId, Code, Name, DecisionNo, DecisionDate, ValidFrom, ValidTo, CreatedBy)
        VALUES (@CompanyId, @Code, @Name, @DecisionNo, @DecisionDate, @ValidFrom, @ValidTo, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Version binary(8) = (SELECT RowVersion FROM inv.ConfusableGroup WITH (UPDLOCK, ROWLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
        IF @Version IS NULL
            THROW 54018, N'Grupa de confuzie nu există în firma curentă.', 1;
        IF @Version <> @RowVersion
            THROW 54014, N'Grupa a fost modificată de alt utilizator; reîncărcați datele.', 1;
        UPDATE inv.ConfusableGroup
        SET Code = @Code, Name = @Name, DecisionNo = @DecisionNo, DecisionDate = @DecisionDate, ValidFrom = @ValidFrom, ValidTo = @ValidTo,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
        DELETE FROM inv.ConfusableGroupItem WHERE ConfusableGroupId = @Id AND ItemVariantId NOT IN (SELECT Id FROM @Variants);
    END;

    INSERT INTO inv.ConfusableGroupItem (ConfusableGroupId, ItemVariantId)
    SELECT @Id, v.Id FROM @Variants AS v
    WHERE NOT EXISTS (SELECT 1 FROM inv.ConfusableGroupItem WHERE ConfusableGroupId = @Id AND ItemVariantId = v.Id);

    SELECT Id, RowVersion FROM inv.ConfusableGroup WHERE Id = @Id;
END;
