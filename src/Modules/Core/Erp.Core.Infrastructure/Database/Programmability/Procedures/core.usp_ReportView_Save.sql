CREATE OR ALTER PROCEDURE core.usp_ReportView_Save
    @UserId           int,
    @CompanyId        int,
    @Id               int = NULL,
    @ReportCode       varchar(80),
    @Name             nvarchar(100),
    @FiltersJson      nvarchar(max) = NULL,
    @ColumnsJson      nvarchar(max) = NULL,
    @SortJson         nvarchar(max) = NULL,
    @SharedWithRoleId int = NULL,
    @IsDefault        bit = 0,
    @RowVersion       varbinary(8) = NULL
AS
BEGIN
    -- Creeaza sau modifica o vizualizare proprie (02.01, 3.5). 50061: nu exista sau nu e a utilizatorului; 50062: numele exista deja la acelasi raport;
    -- 50063: versiune depasita (modificata intre timp). Implicita noua o inlocuieste pe cea veche a aceluiasi raport (cel mult una, UX_ReportView_Default).
    -- Intoarce Id-ul si versiunea noua, plus Id-ul si versiunea noua ale fostei implicite (goale daca nu s-a schimbat).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @FiltersJson IS NOT NULL AND ISJSON(@FiltersJson) = 0 OR @ColumnsJson IS NOT NULL AND ISJSON(@ColumnsJson) = 0 OR @SortJson IS NOT NULL AND ISJSON(@SortJson) = 0
        THROW 50021, N'Filtrele, coloanele și sortarea trebuie să fie JSON valid.', 1;

    IF @SharedWithRoleId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Role WHERE Id = @SharedWithRoleId)
        THROW 50021, N'Rolul cu care se partajează nu există.', 1;

    IF @Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.ReportView WHERE Id = @Id AND CompanyId = @CompanyId AND OwnerUserId = @UserId)
        THROW 50061, N'Vizualizarea nu există sau nu vă aparține.', 1;

    IF EXISTS (SELECT 1 FROM core.ReportView WHERE CompanyId = @CompanyId AND OwnerUserId = @UserId AND ReportCode = @ReportCode AND [Name] = @Name AND (@Id IS NULL OR Id <> @Id))
        THROW 50062, N'Aveți deja o vizualizare cu acest nume la acest raport.', 1;

    DECLARE @Former TABLE (Id int NOT NULL, RowVersion binary(8) NOT NULL);

    BEGIN TRANSACTION;

    IF @IsDefault = 1
        UPDATE core.ReportView SET IsDefault = 0, ModifiedAt = SYSUTCDATETIME()
        OUTPUT inserted.Id, inserted.RowVersion INTO @Former (Id, RowVersion)
        WHERE CompanyId = @CompanyId AND OwnerUserId = @UserId AND ReportCode = @ReportCode AND IsDefault = 1 AND (@Id IS NULL OR Id <> @Id);

    IF @Id IS NULL
    BEGIN
        INSERT core.ReportView (CompanyId, OwnerUserId, ReportCode, [Name], FiltersJson, ColumnsJson, SortJson, SharedWithRoleId, IsDefault)
        VALUES (@CompanyId, @UserId, @ReportCode, @Name, @FiltersJson, @ColumnsJson, @SortJson, @SharedWithRoleId, @IsDefault);
        SET @Id = CAST(SCOPE_IDENTITY() AS int);
    END
    ELSE
    BEGIN
        UPDATE core.ReportView
        SET [Name] = @Name, FiltersJson = @FiltersJson, ColumnsJson = @ColumnsJson, SortJson = @SortJson, SharedWithRoleId = @SharedWithRoleId,
            IsDefault = @IsDefault, ModifiedAt = SYSUTCDATETIME()
        WHERE Id = @Id AND (@RowVersion IS NULL OR RowVersion = @RowVersion);
        IF @@ROWCOUNT = 0
            THROW 50063, N'Vizualizarea a fost modificată între timp. Reîncărcați-o.', 1;
    END;

    COMMIT TRANSACTION;
    SELECT v.Id, v.RowVersion, f.Id AS FormerDefaultId, f.RowVersion AS FormerDefaultRowVersion
    FROM core.ReportView AS v LEFT JOIN @Former AS f ON f.Id <> v.Id
    WHERE v.Id = @Id;
END;
