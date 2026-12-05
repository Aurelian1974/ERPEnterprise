CREATE OR ALTER PROCEDURE sales.usp_EInvoiceScopeRule_Save
    @CompanyId    int,
    @Id           int = NULL,
    @Code         nvarchar(20),
    @Name         nvarchar(150),
    @PartnerScope tinyint,
    @Mode         tinyint,
    @ValidFrom    date,
    @ValidTo      date = NULL,
    @LegalBasis   nvarchar(200) = NULL,
    @IsActive     bit,
    @RowVersion   binary(8) = NULL,
    @UserId       int
AS
BEGIN
    -- Regula e-Factura a firmei (02.03 V5 3.7). Regula livrata (IsSystem) se poate doar activa sau dezactiva (52563); codul e unic in firma (52562);
    -- valorile sunt valide (52560). Lipsa (52561); versiune (52564). Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NULLIF(LTRIM(RTRIM(@Code)), N'') IS NULL OR NULLIF(LTRIM(RTRIM(@Name)), N'') IS NULL OR @PartnerScope NOT BETWEEN 1 AND 4 OR @Mode NOT IN (0, 1, 2)
       OR (@ValidTo IS NOT NULL AND @ValidTo < @ValidFrom)
        THROW 52560, N'Regula e-Factura nu e validă: codul, denumirea, tipul clientului, modul și intervalul de valabilitate.', 1;

    BEGIN TRANSACTION;
    IF @Id IS NOT NULL
    BEGIN
        DECLARE @IsSystem bit, @Current binary(8), @Owner int;
        SELECT @IsSystem = IsSystem, @Current = RowVersion, @Owner = CompanyId FROM sales.EInvoiceScopeRule WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id;
        IF @IsSystem IS NULL OR (@Owner IS NOT NULL AND @Owner <> @CompanyId)
            THROW 52561, N'Regula e-Factura nu există.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52564, N'Regula a fost schimbată de alt utilizator; reîncărcați datele.', 1;
        IF @IsSystem = 1
        BEGIN
            IF EXISTS (SELECT 1 FROM sales.EInvoiceScopeRule WHERE Id = @Id AND (CodeKey <> UPPER(@Code) OR PartnerScope <> @PartnerScope OR Mode <> @Mode
                       OR ValidFrom <> @ValidFrom OR ISNULL(ValidTo, '99991231') <> ISNULL(@ValidTo, '99991231')
                       OR Name <> LTRIM(RTRIM(@Name)) OR ISNULL(LegalBasis, N'') <> ISNULL(@LegalBasis, N'')))
                THROW 52563, N'Regula livrată se poate doar activa sau dezactiva; adăugați o regulă proprie de la data schimbării.', 1;
            UPDATE sales.EInvoiceScopeRule SET IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
        END
        ELSE
            UPDATE sales.EInvoiceScopeRule SET Code = @Code, Name = @Name, PartnerScope = @PartnerScope, Mode = @Mode, ValidFrom = @ValidFrom, ValidTo = @ValidTo,
                LegalBasis = NULLIF(@LegalBasis, N''), IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE Id = @Id;
    END
    ELSE
    BEGIN
        IF EXISTS (SELECT 1 FROM sales.EInvoiceScopeRule WHERE (CompanyId = @CompanyId OR CompanyId IS NULL) AND CodeKey = UPPER(@Code))
            THROW 52562, N'Există deja o regulă e-Factura cu acest cod.', 1;
        INSERT INTO sales.EInvoiceScopeRule (CompanyId, Code, Name, PartnerScope, Mode, ValidFrom, ValidTo, LegalBasis, IsActive, CreatedBy)
        VALUES (@CompanyId, @Code, @Name, @PartnerScope, @Mode, @ValidFrom, @ValidTo, NULLIF(@LegalBasis, N''), @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END;
    COMMIT;
    SELECT Id, RowVersion FROM sales.EInvoiceScopeRule WHERE Id = @Id;
END;
