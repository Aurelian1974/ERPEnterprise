CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_Approve
    @CompanyId  int,
    @UserId     int,
    @Id         bigint,
    @RowVersion binary(8),
    @Approve    bit
AS
BEGIN
    -- Aprobarea ciornei de iesire de catre Seful administrativ (02.15 M5 3.1, 8) sau retragerea ei (@Approve = 0). Casarea si trecerea in OB se
    -- valideaza numai aprobate (65620); o salvare ulterioara anuleaza aprobarea. Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = Status, @Current = RowVersion FROM fa.AssetDisposal WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Ieșirea nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65405, N'Se aprobă numai ciorna ieșirii.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Ieșirea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;

    UPDATE fa.AssetDisposal
    SET ApprovedAt = CASE WHEN @Approve = 1 THEN SYSUTCDATETIME() END, ApprovedBy = CASE WHEN @Approve = 1 THEN @UserId END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT Id, RowVersion FROM fa.AssetDisposal WHERE Id = @Id;
END;
