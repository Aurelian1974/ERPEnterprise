CREATE OR ALTER PROCEDURE fin.usp_VatRegister_ByPartner
    @CompanyId  int,
    @From       date,
    @To         date
AS
BEGIN
    -- Datele D394 si D390 ale unei perioade (C4 4.2): registrul exigibil in perioada, pe partener (cod fiscal, tara), tip de operatiune si cota,
    -- cu numarul de documente distincte. C4.4b: tipul partenerului din Nucleu (core.Partner.PartnerType: 1 persoana juridica din Romania, 2 din UE, 3 din afara
    -- UE, 4 persoana fizica); fara partener, 4 daca nu are cod fiscal si 1 daca are;
    -- regimul special, bonurile fiscale (documentele Sales.FiscalReceipt, Pos.Receipt) si, pentru stornarile documentelor din perioade
    -- anterioare, perioada corectata (luna documentului stornat, „AAAA-LL”).
    -- Randurile se aduna pe partenerul efectiv (N5.6, SP-24), dar codul fiscal, tara si tipul raman cele de pe document: documentele cu alt cod
    -- fiscal decat al partenerului pastrat se declara pe codul cu care au fost emise.
    -- Randul fara baza si fara TVA, numai cu TVA dedus (avansul regularizat cu alta deducere decat a facturii finale, R209), corecteaza deducerea din D300;
    -- nu e o operatiune de declarat pe partener si nu se numara ca document.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT COALESCE(pe.EffectivePartnerId, v.PartnerId) AS PartnerId, v.PartnerFiscalCode, v.PartnerCountryCode, MAX(v.PartnerName) AS PartnerName, v.OperationTypeCode, v.VatRatePercent,
        COUNT(DISTINCT CONCAT(v.SourceDocumentType, '|', v.SourceDocumentId)) AS Documents, SUM(v.BaseRon) AS BaseRon, SUM(v.VatRon) AS VatRon,
        CAST(ISNULL(p.PartnerType, CASE WHEN v.PartnerFiscalCode IS NULL THEN 4 ELSE 1 END) AS tinyint) AS PartnerType, v.IsSpecialRegime,
        CAST(CASE WHEN v.SourceDocumentType IN ('Sales.FiscalReceipt', 'Pos.Receipt') THEN 1 ELSE 0 END AS bit) AS IsReceipt, c.CorrectionPeriod
    FROM fin.VatEntry AS v
    LEFT JOIN core.Partner AS p ON p.Id = v.PartnerId
    LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = v.PartnerId
    OUTER APPLY (SELECT TOP (1) CAST(CONCAT(o.PeriodYear, '-', RIGHT(CONCAT('0', o.PeriodMonth), 2)) AS char(7)) AS CorrectionPeriod
                 FROM fin.JournalEntry AS e JOIN fin.VatEntry AS o ON o.EntryId = e.ReversalOfId
                 WHERE v.IsReversal = 1 AND e.Id = v.EntryId AND o.PeriodYear IS NOT NULL
                   AND DATEFROMPARTS(o.PeriodYear, o.PeriodMonth, 1) < @From
                 ORDER BY o.PeriodYear, o.PeriodMonth) AS c
    WHERE v.CompanyId = @CompanyId AND v.ExigibilityDate BETWEEN @From AND @To AND (v.BaseRon <> 0 OR v.VatRon <> 0)
    GROUP BY COALESCE(pe.EffectivePartnerId, v.PartnerId), v.PartnerFiscalCode, v.PartnerCountryCode, v.OperationTypeCode, v.VatRatePercent, p.PartnerType, v.IsSpecialRegime,
        CASE WHEN v.SourceDocumentType IN ('Sales.FiscalReceipt', 'Pos.Receipt') THEN 1 ELSE 0 END, c.CorrectionPeriod
    ORDER BY v.OperationTypeCode, v.PartnerFiscalCode;
END;
