CREATE OR ALTER PROCEDURE sales.usp_SalesApprovalRule_Save
    @CompanyId            int,
    @Id                   int = NULL,
    @Kind                 tinyint,
    @AppliesTo            tinyint,
    @Level                tinyint,
    @RoleId               int,
    @MaxNetAmountRon      decimal(19,4) = NULL,
    @MaxExtraPaymentDays  smallint = NULL,
    @MaxManualDiscountPct decimal(9,4) = NULL,
    @MaxTotalDiscountPct  decimal(9,4) = NULL,
    @MinMarginPct         decimal(9,4) = NULL,
    @AllowBelowCost       bit = NULL,
    @IsActive             bit,
    @RowVersion           binary(8) = NULL,
    @UserId               int
AS
BEGIN
    -- Adauga sau modifica o regula de aprobare (V2 3.9). Rolul inexistent (52018); aceeasi combinatie tip, nivel, rol (52021). Lipsa (52020); versiune (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.Role WHERE Id = @RoleId)
        THROW 52018, N'Rolul nu există.', 1;

    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sales.SalesApprovalRule WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND Kind = @Kind AND [Level] = @Level AND RoleId = @RoleId
               AND (@Id IS NULL OR Id <> @Id))
        THROW 52021, N'Există deja o regulă pentru acest rol pe același nivel.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.SalesApprovalRule (CompanyId, Kind, AppliesTo, [Level], RoleId, MaxNetAmountRon, MaxExtraPaymentDays, MaxManualDiscountPct,
            MaxTotalDiscountPct, MinMarginPct, AllowBelowCost, IsActive, CreatedBy)
        VALUES (@CompanyId, @Kind, @AppliesTo, @Level, @RoleId, @MaxNetAmountRon, @MaxExtraPaymentDays, @MaxManualDiscountPct, @MaxTotalDiscountPct, @MinMarginPct,
            @AllowBelowCost, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        DECLARE @Current binary(8) = (SELECT RowVersion FROM sales.SalesApprovalRule WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
        IF @Current IS NULL
            THROW 52020, N'Regula nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Regula a fost schimbată de alt utilizator; reîncărcați datele.', 1;
        UPDATE sales.SalesApprovalRule
        SET Kind = @Kind, AppliesTo = @AppliesTo, [Level] = @Level, RoleId = @RoleId, MaxNetAmountRon = @MaxNetAmountRon, MaxExtraPaymentDays = @MaxExtraPaymentDays,
            MaxManualDiscountPct = @MaxManualDiscountPct, MaxTotalDiscountPct = @MaxTotalDiscountPct, MinMarginPct = @MinMarginPct, AllowBelowCost = @AllowBelowCost,
            IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
    END;
    COMMIT;
    SELECT Id, RowVersion FROM sales.SalesApprovalRule WHERE Id = @Id;
END;