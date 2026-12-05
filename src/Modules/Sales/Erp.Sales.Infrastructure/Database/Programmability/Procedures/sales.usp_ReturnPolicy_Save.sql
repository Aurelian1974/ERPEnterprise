CREATE OR ALTER PROCEDURE sales.usp_ReturnPolicy_Save
    @CompanyId         int,
    @Id                int = NULL,
    @Code              nvarchar(20),
    @Name              nvarchar(100),
    @MaxDays           smallint,
    @RequiresApproval  bit,
    @ApprovalValidDays smallint,
    @RestockingFeePct  decimal(9,4),
    @CreditMode        tinyint,
    @IsDefault         bit,
    @IsActive          bit,
    @Reasons           nvarchar(max),
    @RowVersion        binary(8) = NULL,
    @UserId            int
AS
BEGIN
    -- Politica de retur (02.03, V6 3.6) cu motivele acceptate (@Reasons: JSON cu identificatorii; gol = toate motivele). Codul e unic in firma (52015);
    -- politica implicita e una singura si activa: alegerea alteia o scoate pe cea veche. Lipsa (52020); versiune diferita (52017); motiv care nu e de
    -- retur (52018).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    IF EXISTS (SELECT 1 FROM sales.ReturnPolicy WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND CodeKey = UPPER(@Code) AND (@Id IS NULL OR Id <> @Id))
        THROW 52015, N'Există deja o politică de retur cu acest cod.', 1;
    IF EXISTS (SELECT 1 FROM OPENJSON(@Reasons) AS j WHERE NOT EXISTS (SELECT 1 FROM sales.ReasonCode AS r WHERE r.Id = TRY_CAST(j.[value] AS int) AND r.Kind = 3))
        THROW 52018, N'Politica acceptă doar motive de retur.', 1;
    IF @IsDefault = 1 AND @IsActive = 0
        THROW 52018, N'Politica implicită nu poate fi inactivă.', 1;

    IF @Id IS NOT NULL
    BEGIN
        DECLARE @Current binary(8), @WasDefault bit;
        SELECT @Current = RowVersion, @WasDefault = IsDefault FROM sales.ReturnPolicy WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Current IS NULL
            THROW 52020, N'Politica de retur nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Politica a fost schimbată de alt utilizator; reîncărcați datele.', 1;
        IF @WasDefault = 1 AND @IsDefault = 0
            THROW 52018, N'Firma are o politică implicită; alegeți alta ca implicită în locul ei.', 1;
    END;

    IF @IsDefault = 1
        UPDATE sales.ReturnPolicy SET IsDefault = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE CompanyId = @CompanyId AND IsDefault = 1 AND (@Id IS NULL OR Id <> @Id);

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.ReturnPolicy (CompanyId, Code, Name, MaxDays, RequiresApproval, ApprovalValidDays, RestockingFeePct, CreditMode, IsDefault, IsActive,
            CreatedBy)
        VALUES (@CompanyId, @Code, @Name, @MaxDays, @RequiresApproval, @ApprovalValidDays, @RestockingFeePct, @CreditMode, @IsDefault, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE sales.ReturnPolicy
        SET Code = @Code, Name = @Name, MaxDays = @MaxDays, RequiresApproval = @RequiresApproval, ApprovalValidDays = @ApprovalValidDays,
            RestockingFeePct = @RestockingFeePct, CreditMode = @CreditMode, IsDefault = @IsDefault, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        WHERE Id = @Id;
        DELETE FROM sales.ReturnPolicyReason WHERE PolicyId = @Id;
    END;

    INSERT INTO sales.ReturnPolicyReason (PolicyId, ReasonId)
    SELECT DISTINCT @Id, TRY_CAST(j.[value] AS int) FROM OPENJSON(@Reasons) AS j WHERE TRY_CAST(j.[value] AS int) IS NOT NULL;

    COMMIT;
    SELECT Id, RowVersion FROM sales.ReturnPolicy WHERE Id = @Id;
END;
