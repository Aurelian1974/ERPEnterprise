CREATE OR ALTER PROCEDURE fin.usp_TaxReturn_SetManualValue
    @CompanyId   int,
    @Id          int,
    @RowVersion  binary(8),
    @RowCode     varchar(30),
    @ColumnCode  varchar(20),
    @Value       decimal(19,2) = NULL,
    @Reason      nvarchar(500) = NULL,
    @UserId      int
AS
BEGIN
    -- Valoarea unui rand manual (C4 regula 5, decizia 4): doar randurile pur declarative (51945 pentru un rand calculat), cu motiv (51946);
    -- valoarea NULL revine la propunerea calculata. Declaratia depusa nu se modifica (51947); declaratia revine in Ciorna si se recalculeaza.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    DECLARE @Status tinyint, @Version binary(8);
    SELECT @Status = Status, @Version = RowVersion FROM fin.TaxReturn WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 51941, N'Declarația nu există.', 1;
    IF @Version <> @RowVersion
        THROW 51942, N'Declarația a fost modificată între timp.', 1;
    IF @Status >= 4
        THROW 51947, N'Declarația e depusă; o corecție se face prin rectificativă.', 1;
    DECLARE @Manual bit = (SELECT IsManual FROM fin.TaxReturnLine WHERE ReturnId = @Id AND RowCode = @RowCode AND ColumnCode = @ColumnCode);
    IF @Manual IS NULL
        THROW 51941, N'Rândul declarației nu există.', 1;
    IF @Manual = 0
        THROW 51945, N'Rândurile calculate nu se editează; corecția se face prin document sau notă contabilă.', 1;
    IF @Value IS NOT NULL AND NULLIF(LTRIM(RTRIM(@Reason)), N'') IS NULL
        THROW 51946, N'Scrieți motivul valorii introduse manual.', 1;

    UPDATE fin.TaxReturnLine
    SET ManualValue = @Value, ManualReason = CASE WHEN @Value IS NULL THEN NULL ELSE LTRIM(RTRIM(@Reason)) END
    WHERE ReturnId = @Id AND RowCode = @RowCode AND ColumnCode = @ColumnCode;
    UPDATE fin.TaxReturn SET Status = 1, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    COMMIT TRANSACTION;
END;
