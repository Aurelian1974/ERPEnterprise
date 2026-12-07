CREATE OR ALTER PROCEDURE fin.usp_TaxReturn_CreateCorrective
    @CompanyId  int,
    @Id         int,
    @UserId     int
AS
BEGIN
    -- Rectificativa unei declaratii depuse (C4 4.5, C4.2b): Kind 2, legata de declaratia in vigoare a perioadei, in Ciorna, cu randurile ei
    -- (valorile manuale si motivele raman; cele calculate le rescrie recalcularea care urmeaza). Doar o declaratie depusa in vigoare se
    -- corecteaza (51948); daca perioada are deja o declaratie in lucru, se intoarce aceea. Intoarce Id-ul rectificativei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;
    DECLARE @Status tinyint, @Form varchar(10), @From date;
    SELECT @Status = Status, @Form = FormCode, @From = PeriodFrom FROM fin.TaxReturn WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 51941, N'Declarația nu există.', 1;
    IF @Status <> 4
        THROW 51948, N'Rectificativa se creează doar pentru declarația depusă în vigoare.', 1;

    DECLARE @New int = (SELECT Id FROM fin.TaxReturn WITH (UPDLOCK, HOLDLOCK)
                        WHERE CompanyId = @CompanyId AND FormCode = @Form AND PeriodFrom = @From AND Status < 4);
    IF @New IS NULL
    BEGIN
        INSERT INTO fin.TaxReturn (CompanyId, FormCode, PeriodFrom, PeriodTo, Kind, CorrectsReturnId, DueDate, CalculatedAt, CalculatedBy, CalculationHash,
            AmountDue, AmountRefundable, FormVersionId, RefundRequested, CreatedBy)
        SELECT CompanyId, FormCode, PeriodFrom, PeriodTo, 2, Id, DueDate, SYSUTCDATETIME(), @UserId, CalculationHash, AmountDue, AmountRefundable,
            FormVersionId, RefundRequested, @UserId
        FROM fin.TaxReturn WHERE Id = @Id;
        SET @New = SCOPE_IDENTITY();
        INSERT INTO fin.TaxReturnLine (ReturnId, RowCode, ColumnCode, Label, SortOrder, IsManual, CalculatedValue, ManualValue, ManualReason)
        SELECT @New, RowCode, ColumnCode, Label, SortOrder, IsManual, CalculatedValue, ManualValue, ManualReason FROM fin.TaxReturnLine WHERE ReturnId = @Id;
    END;
    COMMIT TRANSACTION;

    SELECT @New;
END;
