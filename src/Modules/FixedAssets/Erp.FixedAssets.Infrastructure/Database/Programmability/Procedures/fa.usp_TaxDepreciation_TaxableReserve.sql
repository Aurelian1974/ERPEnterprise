CREATE OR ALTER PROCEDURE fa.usp_TaxDepreciation_TaxableReserve
    @CompanyId    int,
    @Year         int,
    @ThroughMonth tinyint
AS
BEGIN
    -- Rezerva din reevaluare devenita impozabila (02.15 M3 6, pasul M4.4; IFiscalDepreciationQuery.RevaluationReserveTaxable): transferul lunar de pe
    -- regimul TAX (fa.AssetLedger, REVALUATION_TRANSFER din AML, pe grupele cu RevaluationAffectsTax), cumulat de la inceputul anului pana la luna data.
    SET NOCOUNT ON;

    DECLARE @From date = DATEFROMPARTS(@Year, 1, 1), @To date = DATEFROMPARTS(@Year, @ThroughMonth, 1);

    SELECT ISNULL(-SUM(g.ReserveDelta), 0) AS TaxableReserve
    FROM fa.AssetLedger AS g
    JOIN fa.Asset AS a ON a.Id = g.AssetId
    WHERE a.CompanyId = @CompanyId AND g.BookCode = 'TAX' AND g.MovementType = 'REVALUATION_TRANSFER'
      AND g.PeriodDate >= @From AND g.PeriodDate <= @To;
END;
