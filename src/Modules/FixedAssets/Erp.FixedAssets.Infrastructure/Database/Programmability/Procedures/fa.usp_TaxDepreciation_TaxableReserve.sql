CREATE OR ALTER PROCEDURE fa.usp_TaxDepreciation_TaxableReserve
    @CompanyId    int,
    @Year         int,
    @ThroughMonth tinyint
AS
BEGIN
    -- Rezerva din reevaluare devenita impozabila (02.15 M3 6, pasul M4.4; IFiscalDepreciationQuery.RevaluationReserveTaxable; Codul fiscal art. 26
    -- alin. (6)), cumulata de la inceputul anului pana la sfarsitul lunii date: transferul lunar de pe regimul TAX (fa.AssetLedger, REVALUATION_TRANSFER
    -- din AML, pe grupele cu RevaluationAffectsTax) si rezerva TAX ramasa la iesirile validate (nestornate) pe care valoarea fiscala ramasa e deductibila,
    -- vanzarea, transferul in grup, casarea, trecerea in obiecte de inventar si lipsa imputata, asigurata sau din calamitate (aceleasi ca
    -- DisposedTaxNetValue; raspunsul 7 al expertului contabil: rezerva devine impozabila daca si numai daca cheltuiala iesirii e deductibila).
    -- Donatia si aportul nu intra (aportul simplu asteapta confirmarea fiscala).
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
                   LEFT JOIN fa.AssetDisposalLine AS p ON p.Id = l.ParentLineId
                   LEFT JOIN fa.AssetDisposalCharge AS c ON c.AssetDisposalId = d.Id AND c.AssetId = ISNULL(p.AssetId, l.AssetId)
                   WHERE d.CompanyId = @CompanyId AND d.Status = 3
                     AND (d.DisposalKind IN ('SALE', 'GROUP', 'SCRAP', 'TO_OB')
                          OR (d.DisposalKind = 'SHORTAGE' AND (c.Treatment IN (1, 3) OR (c.Treatment = 2 AND c.IsCalamity = 1))))
                     AND d.DocumentDate >= @From AND d.DocumentDate <= @ToDay), 0) AS TaxableReserve;
END;
