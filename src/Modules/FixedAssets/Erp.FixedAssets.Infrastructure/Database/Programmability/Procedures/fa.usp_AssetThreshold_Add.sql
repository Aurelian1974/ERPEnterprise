CREATE OR ALTER PROCEDURE fa.usp_AssetThreshold_Add
    @CompanyId      int,
    @ValidFrom      date,
    @Amount         decimal(19,4),
    @LegalReference nvarchar(200),
    @UserId         int
AS
BEGIN
    -- Rand nou de prag (02.15 M1 4.3); luna inchisa e verificata de aplicatie prin C3. Doua randuri cu aceeasi data: 65006.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM fa.AssetThreshold WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND ValidFrom = @ValidFrom)
        THROW 65006, N'Există deja un prag de la această dată.', 1;

    INSERT INTO fa.AssetThreshold (CompanyId, ValidFrom, Amount, LegalReference, CreatedBy)
    VALUES (@CompanyId, @ValidFrom, @Amount, @LegalReference, @UserId);

    SELECT CAST(SCOPE_IDENTITY() AS int) AS Id;
END;
