CREATE OR ALTER PROCEDURE fin.usp_PeriodCloseStep_Confirm
    @CompanyId  int,
    @PeriodId   int,
    @StepCode   varchar(40),
    @Confirm    bit,
    @Note       nvarchar(500),
    @UserId     int
AS
BEGIN
    -- Confirmarea unui pas propriu pe o luna (C3 3.3; Fin 1.25) sau anularea ei: numai pasii proprii activi (51917), numai pe o luna a firmei care
    -- nu e inchisa (51918). Confirmarea repetata pastreaza prima (cine si cand), cu nota noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM fin.PeriodCloseStepDefinition WHERE Code = @StepCode AND IsSystem = 0 AND IsActive = 1)
        THROW 51917, N'Pasul nu există sau nu e un pas propriu activ.', 1;
    IF NOT EXISTS (SELECT 1 FROM fin.AccountingPeriod WHERE Id = @PeriodId AND CompanyId = @CompanyId AND Status < 3)
        THROW 51918, N'Luna e închisă: confirmările pașilor nu se mai schimbă.', 1;

    IF @Confirm = 0
    BEGIN
        DELETE FROM fin.PeriodCloseStepConfirmation WHERE CompanyId = @CompanyId AND PeriodId = @PeriodId AND StepCode = @StepCode;
        RETURN;
    END;

    UPDATE fin.PeriodCloseStepConfirmation WITH (UPDLOCK, HOLDLOCK) SET Note = @Note
    WHERE CompanyId = @CompanyId AND PeriodId = @PeriodId AND StepCode = @StepCode;
    IF @@ROWCOUNT = 0
        INSERT INTO fin.PeriodCloseStepConfirmation (CompanyId, PeriodId, StepCode, Note, ConfirmedBy)
        VALUES (@CompanyId, @PeriodId, @StepCode, @Note, @UserId);
END;
