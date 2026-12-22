CREATE OR ALTER FUNCTION core.fn_CompanyRounding
(
    @CompanyId int
)
RETURNS TABLE
AS
RETURN
    -- Zecimalele valorii si modul de rotunjire din politica firmei (02.01, 3.5), pentru procedurile care rotunjesc sume cu
    -- core.fn_RoundAmount: aceleasi valori ca IPrecisionService.ResolveAsync(firma, fara articol). Firma inexistenta: niciun rand.
    SELECT p.AmountPrecision AS AmountDecimals, p.RoundingMode
    FROM core.Company AS c
    JOIN core.PrecisionPolicy AS p ON p.Id = c.DefaultPrecisionPolicyId
    WHERE c.Id = @CompanyId;
