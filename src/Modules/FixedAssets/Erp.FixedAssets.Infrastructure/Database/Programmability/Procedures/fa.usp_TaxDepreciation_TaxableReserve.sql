CREATE OR ALTER PROCEDURE fa.usp_TaxDepreciation_TaxableReserve
    @CompanyId    int,
    @Year         int,
    @ThroughMonth tinyint
AS
BEGIN
    -- Rezerva din reevaluare devenita impozabila (02.15 M3 6, pasul M4.4; IFiscalDepreciationQuery.RevaluationReserveTaxable; Codul fiscal art. 26
    -- alin. (6)), cumulata de la inceputul anului pana la sfarsitul lunii date: transferul lunar de pe regimul TAX (fa.AssetLedger, REVALUATION_TRANSFER
    -- din AML, pe grupele cu RevaluationAffectsTax) si rezerva TAX ramasa la iesirile validate (nestornate) pe care valoarea fiscala ramasa e deductibila,
    -- vanzarea, transferul in grup, casarea si trecerea in obiecte de inventar (aceleasi ca DisposedTaxNetValue). Donatia, aportul si lipsa nu intra pana la confirmarea contabilului.
    SET NOCOUNT ON;

    DECLARE @From date = DATEFROMPARTS(@Year, 1, 1), @To date = DATEFROMPARTS(@Year, @ThroughMonth, 1);
    DECLARE @ToDay date = EOMONTH(@To);

    SELECT ISNULL((SELECT -SUM(g.ReserveDelta)
                   FROM fa.AssetLedger AS g
                   JOIN fa.Asset AS a ON a.Id = g.AssetId
                   WHERE a.CompanyId = @CompanyId AND g.BookCode = 'TAX' AND g.MovementType = 'REVALUATION_TRANSFER'
                     AND g.PeriodDate >= @From AND g.PeriodDate <= @To), 0)
         + ISNULL((SELECT SUM(x.RevaluationReserve)
                   FROM fa.AssetDisposal AS d
                   JOIN fa.AssetDisposalLine AS l ON l.AssetDisposalId = d.Id
                   JOIN fa.AssetDisposalLineBook AS x ON x.AssetDisposalLineId = l.Id AND x.BookCode = 'TAX'
                   WHERE d.CompanyId = @CompanyId AND d.Status = 3 AND d.DisposalKind IN ('SALE', 'GROUP', 'SCRAP', 'TO_OB')
                     AND d.DocumentDate >= @From AND d.DocumentDate <= @ToDay), 0) AS TaxableReserve;
END;
