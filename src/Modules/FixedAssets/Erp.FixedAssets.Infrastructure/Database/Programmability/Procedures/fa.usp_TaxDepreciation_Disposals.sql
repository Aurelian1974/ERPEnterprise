CREATE OR ALTER PROCEDURE fa.usp_TaxDepreciation_Disposals
    @CompanyId    int,
    @Year         int,
    @ThroughMonth tinyint
AS
BEGIN
    -- Valorile fiscale la iesire (02.15 M5 9, pasul M5.7; IFiscalDepreciationQuery) din iesirile validate (nestornate) de la inceputul anului pana la
    -- sfarsitul lunii date: valoarea fiscala ramasa (TAX) a fiselor vandute, transferate in grup, casate sau trecute in obiecte de inventar (deductibila,
    -- Codul fiscal art. 28; trecerea in OB dupa raspunsul 2 al expertului contabil, 12.12.2026);
    -- valoarea fiscala ramasa a lipsurilor neimputabile (nedeductibila, art. 25 alin. 4 lit. c, cu exceptiile pe care le decide C4); valoarea neta
    -- BOOK a donatiilor marcate sponsorizare (baza creditului fiscal, art. 25 alin. 4 lit. i). Componentele urmeaza tratamentul fisei parinte.
    -- Raspunsul 7 al expertului contabil (12.12.2026): lipsa imputata, cea acoperita de asigurare si cea neimputabila din calamitate sau forta majora
    -- au valoarea fiscala ramasa deductibila (in DisposedTaxNetValue); numai lipsa neimputabila fara calamitate ramane nedeductibila.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @From date = DATEFROMPARTS(@Year, 1, 1), @To date = EOMONTH(DATEFROMPARTS(@Year, @ThroughMonth, 1));

    SELECT ISNULL(SUM(CASE WHEN d.DisposalKind IN ('SALE', 'GROUP', 'SCRAP', 'TO_OB')
                             OR (d.DisposalKind = 'SHORTAGE' AND (c.Treatment IN (1, 3) OR (c.Treatment = 2 AND c.IsCalamity = 1))) THEN x.NetValue END), 0)
               AS DisposedTaxNetValue,
           ISNULL(SUM(CASE WHEN d.DisposalKind = 'SHORTAGE' AND c.Treatment = 2 AND c.IsCalamity = 0 THEN x.NetValue END), 0) AS ShortageNonDeductible,
           ISNULL(SUM(CASE WHEN d.DisposalKind = 'DONATION' AND d.IsSponsorship = 1 THEN b.NetValue END), 0) AS SponsorshipValue
    FROM fa.AssetDisposal AS d
    JOIN fa.AssetDisposalLine AS l ON l.AssetDisposalId = d.Id
    LEFT JOIN fa.AssetDisposalLine AS p ON p.Id = l.ParentLineId
    LEFT JOIN fa.AssetDisposalCharge AS c ON c.AssetDisposalId = d.Id AND c.AssetId = ISNULL(p.AssetId, l.AssetId)
    LEFT JOIN fa.AssetDisposalLineBook AS b ON b.AssetDisposalLineId = l.Id AND b.BookCode = 'BOOK'
    LEFT JOIN fa.AssetDisposalLineBook AS x ON x.AssetDisposalLineId = l.Id AND x.BookCode = 'TAX'
    WHERE d.CompanyId = @CompanyId AND d.Status = 3 AND d.DocumentDate >= @From AND d.DocumentDate <= @To;
END;
