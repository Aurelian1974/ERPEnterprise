CREATE OR ALTER PROCEDURE sales.usp_PriceChange_ApplyDue
    @CompanyId int,
    @Today     date,
    @UserId    int
AS
BEGIN
    -- Intrarea in vigoare a modificarilor aprobate ale firmei (02.03, V2 3.3, jobul de la 00:05): liniile sunt scrise de la aprobare, aici doar starea
    -- trece in „Aplicata”. Intoarce modificarile aplicate acum (pentru evenimentul PreturiVanzareModificate).
    -- Cifrele (SP-29): PriceChange.Status 3 = aprobata, 4 = aplicata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE sales.PriceChange
    SET Status = 4, AppliedAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    OUTPUT inserted.Id
    WHERE CompanyId = @CompanyId AND Status = 3 AND EffectiveFrom <= @Today;
END;
