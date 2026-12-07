CREATE OR ALTER PROCEDURE fin.usp_ProfitTaxRegime_Save
    @CompanyId  int,
    @ValidFrom  date,
    @Regime     tinyint,
    @Rate       decimal(5,2) = NULL,
    @Note       nvarchar(300) = NULL,
    @UserId     int
AS
BEGIN
    -- Regimul firmei de la o data (C4.6b): creat sau inlocuit pe aceeasi data de vigoare. Nu se schimba regimul unui trimestru al carui impozit
    -- este deja contat (51956): intai se storneaza nota fisei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF EXISTS (SELECT 1 FROM fin.ProfitTaxComputation AS c
               JOIN fin.FiscalYear AS y ON y.CompanyId = c.CompanyId AND y.Year = c.Year
               WHERE c.CompanyId = @CompanyId AND c.EntryId IS NOT NULL AND ISNULL(c.PostedAmount, 0) <> 0
                 AND EOMONTH(DATEADD(MONTH, 3 * c.Quarter - 1, y.StartDate)) >= @ValidFrom)
        THROW 51956, N'Impozitul unui trimestru din perioada regimului este deja contat.', 1;
    BEGIN TRANSACTION;
    UPDATE fin.ProfitTaxRegime WITH (UPDLOCK, HOLDLOCK) SET Regime = @Regime, Rate = @Rate, Note = @Note, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId AND ValidFrom = @ValidFrom;
    IF @@ROWCOUNT = 0
        INSERT INTO fin.ProfitTaxRegime (CompanyId, ValidFrom, Regime, Rate, Note, CreatedBy) VALUES (@CompanyId, @ValidFrom, @Regime, @Rate, @Note, @UserId);
    COMMIT;
    SELECT Id FROM fin.ProfitTaxRegime WHERE CompanyId = @CompanyId AND ValidFrom = @ValidFrom;
END;
