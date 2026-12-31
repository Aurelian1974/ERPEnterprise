CREATE OR ALTER PROCEDURE purch.usp_SupplierItemMatchRule_Save
    @Id            int = NULL,
    @CompanyId     int,
    @PartnerId     int,
    @Pattern       nvarchar(300),
    @PatternSearch nvarchar(300),
    @ItemVariantId int,
    @Priority      int,
    @CostCenterId  int = NULL,
    @ProjectId     int = NULL,
    @IsActive      bit,
    @RowVersion    binary(8) = NULL,
    @ActorId       int
AS
BEGIN
    -- Regula de potrivire pe denumire (02.04, A1 3.5): tipar simplu cu *, fara expresii regulate si fara SQL. Tipar gol sau doar din * : 53007;
    -- furnizor inexistent sau inactiv: 53015; varianta inexistenta ori, la regula activa, cu ea sau articolul ei inactive: 53015; partener fara rol de furnizor: 53002;
    -- randul lipseste: 53017; versiune diferita: 53014;
    -- acelasi tipar activ de doua ori la furnizor, in firma: 53018 (a doua regula nu s-ar aplica niciodata).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @Pattern = LTRIM(RTRIM(@Pattern));
    IF @Pattern = N'' OR @PatternSearch IS NULL OR LTRIM(RTRIM(@PatternSearch)) = N'' OR @PatternSearch NOT LIKE N'%[^*]%'
        THROW 53007, N'Tiparul trebuie să conțină și text, nu doar *.', 1;

    DECLARE @IsSupplier bit = (SELECT IsSupplier FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsSupplier IS NULL
        THROW 53015, N'Furnizorul nu există sau este inactiv.', 1;
    IF @IsSupplier = 0
        THROW 53002, N'Partenerul nu are rolul de furnizor.', 1;

    -- Regula unui articol dezactivat intre timp se poate opri.
    IF NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v JOIN core.Item AS i ON i.Id = v.ItemId
                   WHERE v.Id = @ItemVariantId AND (@IsActive = 0 OR (v.IsActive = 1 AND i.IsActive = 1)))
        THROW 53015, N'Varianta articolului nu există sau este inactivă.', 1;
    -- Referintele sunt ale firmei curente (SP-25; R115).
    IF EXISTS (SELECT 1 FROM (VALUES (@CostCenterId, 'COST_CENTER'), (@ProjectId, 'PROJECT')) AS x (Id, DimensionType)
               WHERE x.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS d
                   WHERE d.Id = x.Id AND d.CompanyId = @CompanyId AND d.DimensionType = x.DimensionType))
        THROW 53015, N'Centrul de cost sau proiectul regulii nu există în firmă.', 1;
    -- Unicitatea o tine UX_SupplierItemMatchRule_Pattern; verificarea da mesajul, iar blocarea pana la sfarsitul tranzactiei il da si la doua salvari simultane.
    IF @IsActive = 1 AND EXISTS (SELECT 1 FROM purch.SupplierItemMatchRule WITH (UPDLOCK, HOLDLOCK)
                                 WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND IsActive = 1 AND PatternSearch = @PatternSearch AND (@Id IS NULL OR Id <> @Id))
        THROW 53018, N'Furnizorul are deja o regulă activă cu acest tipar; modificați-o pe aceea.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO purch.SupplierItemMatchRule (CompanyId, PartnerId, Pattern, PatternSearch, ItemVariantId, Priority, CostCenterId, ProjectId, IsActive, CreatedBy)
        VALUES (@CompanyId, @PartnerId, @Pattern, @PatternSearch, @ItemVariantId, @Priority, @CostCenterId, @ProjectId, @IsActive, @ActorId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM purch.SupplierItemMatchRule WHERE Id = @Id AND CompanyId = @CompanyId)
            THROW 53017, N'Regula nu există.', 1;

        UPDATE purch.SupplierItemMatchRule
        SET PartnerId = @PartnerId, Pattern = @Pattern, PatternSearch = @PatternSearch, ItemVariantId = @ItemVariantId, Priority = @Priority,
            CostCenterId = @CostCenterId, ProjectId = @ProjectId, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
        WHERE Id = @Id AND CompanyId = @CompanyId AND RowVersion = @RowVersion;

        IF @@ROWCOUNT = 0
            THROW 53014, N'Regula a fost modificată de alt utilizator; reîncărcați datele.', 1;
    END;

    SELECT Id, RowVersion FROM purch.SupplierItemMatchRule WHERE Id = @Id;
END;
