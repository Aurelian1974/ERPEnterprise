CREATE OR ALTER PROCEDURE core.usp_ValueListGroup_Save
    @Id          int = NULL,
    @ValueListId int,
    @ParentId    int = NULL,
    @Code        nvarchar(30),
    @Name        nvarchar(120),
    @SortOrder   int,
    @IsActive    bit,
    @RowVersion  binary(8) = NULL,
    @UserId      int
AS
BEGIN
    -- Grupa unei liste de valori (02.01, 3.3.1): arbore de cel mult 3 niveluri (50078), cod unic in lista (50076); o grupa nu se muta sub propriul subarbore (50078).
    -- Inchiderea tranzitiva (core.ValueListGroupAncestor) se reface pentru grupa si descendentii ei. Mutarea unei grupe cu descendenti nu poate depasi 3 niveluri.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.ValueList WHERE Id = @ValueListId)
        THROW 50027, N'Lista de valori nu există.', 1;
    IF EXISTS (SELECT 1 FROM core.ValueListGroup WITH (UPDLOCK, HOLDLOCK) WHERE ValueListId = @ValueListId AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 50076, N'Codul grupei există deja în listă.', 1;

    DECLARE @Depth tinyint = 1;
    IF @ParentId IS NOT NULL
    BEGIN
        SELECT @Depth = Depth + 1 FROM core.ValueListGroup WHERE Id = @ParentId AND ValueListId = @ValueListId;
        IF @@ROWCOUNT = 0
            THROW 50021, N'Grupa părinte nu există în această listă.', 1;
        IF @Id IS NOT NULL AND (@ParentId = @Id OR EXISTS (SELECT 1 FROM core.ValueListGroupAncestor WHERE GroupId = @ParentId AND AncestorGroupId = @Id))
            THROW 50078, N'O grupă nu poate fi mutată sub ea însăși sau sub un descendent al ei.', 1;
    END;
    IF @Depth > 3
        THROW 50078, N'Grupele au cel mult 3 niveluri.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO core.ValueListGroup (ValueListId, ParentId, Code, Name, Depth, SortOrder, IsActive, CreatedBy)
        VALUES (@ValueListId, @ParentId, @Code, @Name, @Depth, @SortOrder, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Shift int = @Depth - (SELECT Depth FROM core.ValueListGroup WHERE Id = @Id AND ValueListId = @ValueListId);
        IF @Shift IS NULL
            THROW 50027, N'Grupa nu există.', 1;
        IF @Shift > 0 AND EXISTS (SELECT 1 FROM core.ValueListGroupAncestor AS a JOIN core.ValueListGroup AS d ON d.Id = a.GroupId
                                  WHERE a.AncestorGroupId = @Id AND d.Depth + @Shift > 3)
            THROW 50078, N'Grupele au cel mult 3 niveluri.', 1;
        IF @IsActive = 0 AND (EXISTS (SELECT 1 FROM core.ValueListValue WHERE GroupId = @Id AND IsActive = 1)
                              OR EXISTS (SELECT 1 FROM core.ValueListGroup WHERE ParentId = @Id AND IsActive = 1))
            THROW 50010, N'Grupa are valori sau subgrupe active.', 1;

        UPDATE core.ValueListGroup SET ParentId = @ParentId, Code = @Code, Name = @Name, Depth = @Depth, SortOrder = @SortOrder, IsActive = @IsActive,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
            THROW 50077, N'Grupa a fost modificată de alt utilizator; reîncărcați datele.', 1;

        IF @Shift <> 0
            UPDATE d SET Depth = d.Depth + @Shift
            FROM core.ValueListGroup AS d JOIN core.ValueListGroupAncestor AS a ON a.GroupId = d.Id
            WHERE a.AncestorGroupId = @Id AND a.Distance > 0;
    END;

    -- Inchiderea: strabunii grupei (dupa parinte) refacuti pentru grupa si pentru toti descendentii ei.
    DELETE a FROM core.ValueListGroupAncestor AS a
    WHERE a.GroupId IN (SELECT GroupId FROM core.ValueListGroupAncestor WHERE AncestorGroupId = @Id)
      AND a.AncestorGroupId IN (SELECT AncestorGroupId FROM core.ValueListGroupAncestor WHERE GroupId = @Id AND AncestorGroupId <> @Id);

    IF NOT EXISTS (SELECT 1 FROM core.ValueListGroupAncestor WHERE GroupId = @Id AND AncestorGroupId = @Id)
        INSERT INTO core.ValueListGroupAncestor (GroupId, AncestorGroupId, Distance) VALUES (@Id, @Id, 0);

    INSERT INTO core.ValueListGroupAncestor (GroupId, AncestorGroupId, Distance)
    SELECT d.GroupId, p.AncestorGroupId, CAST(d.Distance + p.Distance + 1 AS tinyint)
    FROM core.ValueListGroupAncestor AS d
    JOIN core.ValueListGroupAncestor AS p ON p.GroupId = @ParentId
    WHERE d.AncestorGroupId = @Id AND @ParentId IS NOT NULL;

    SELECT Id, RowVersion FROM core.ValueListGroup WHERE Id = @Id;
END;
