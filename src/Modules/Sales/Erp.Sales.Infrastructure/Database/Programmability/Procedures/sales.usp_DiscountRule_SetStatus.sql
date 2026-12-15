CREATE OR ALTER PROCEDURE sales.usp_DiscountRule_SetStatus
    @CompanyId  int,
    @Id         int,
    @Status     tinyint,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Activarea (2) sau suspendarea (3) unei reguli de discount (V2 3.6), in tranzactia apelantului. Lipsa (52020); versiune diferita (52017);
    -- alta stare ceruta sau regula expirata (52109).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Current binary(8), @ValidTo date;
    SELECT @Current = RowVersion, @ValidTo = ValidTo FROM sales.DiscountRule WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Current IS NULL
        THROW 52020, N'Regula de discount nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Regula a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (2, 3)
        THROW 52109, N'Regula se activează sau se suspendă.', 1;
    IF @Status = 2 AND @ValidTo < CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date)
        THROW 52109, N'Regula a expirat; prelungiți-i valabilitatea înainte de activare.', 1;

    UPDATE sales.DiscountRule SET [Status] = @Status, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    SELECT Id, Code, [Status], ValidFrom, ValidTo, RowVersion FROM sales.DiscountRule WHERE Id = @Id;
END;
