CREATE OR ALTER PROCEDURE fa.usp_MinimumGrossWage_Add
    @CompanyId      int,
    @ValidFrom      date,
    @Amount         decimal(19,2),
    @LegalReference nvarchar(200),
    @UserId         int
AS
BEGIN
    -- Rand nou al salariului minim brut (plan 5.3, punctul 1, D1). Doua randuri cu aceeasi data: 65769.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM fa.MinimumGrossWage WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND ValidFrom = @ValidFrom)
        THROW 65769, N'Există deja un salariu minim de la această dată.', 1;

    INSERT INTO fa.MinimumGrossWage (CompanyId, ValidFrom, Amount, LegalReference, CreatedBy)
    VALUES (@CompanyId, @ValidFrom, @Amount, @LegalReference, @UserId);

    SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;
END;
