CREATE OR ALTER PROCEDURE fin.usp_VatRegister_ByPartner
    @CompanyId  int,
    @From       date,
    @To         date
AS
BEGIN
    -- Datele D394 si D390 ale unei perioade (C4 4.2): registrul exigibil in perioada, pe partener (cod fiscal, tara), tip de operatiune si cota,
    -- cu numarul de documente distincte. C4.4b: tipul partenerului din Nucleu (4 persoana fizica; fara partener si fara cod fiscal, la fel),
    -- regimul special, bonurile fiscale (documentele Sales.FiscalReceipt, Pos.Receipt) si, pentru stornarile documentelor din perioade
    -- anterioare, perioada corectata (luna documentului stornat, „AAAA-LL”).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT v.PartnerId, v.PartnerFiscalCode, v.PartnerCountryCode, MAX(v.PartnerName) AS PartnerName, v.OperationTypeCode, v.VatRatePercent,
        COUNT(DISTINCT CONCAT(v.SourceDocumentType, '|', v.SourceDocumentId)) AS Documents, SUM(v.BaseRon) AS BaseRon, SUM(v.VatRon) AS VatRon,
        CAST(ISNULL(p.PartnerType, CASE WHEN v.PartnerFiscalCode IS NULL THEN 4 ELSE 1 END) AS tinyint) AS PartnerType, v.IsSpecialRegime,
        CAST(CASE WHEN v.SourceDocumentType IN ('Sales.FiscalReceipt', 'Pos.Receipt') THEN 1 ELSE 0 END AS bit) AS IsReceipt, c.CorrectionPeriod
    FROM fin.VatEntry AS v
    LEFT JOIN core.Partner AS p ON p.Id = v.PartnerId
    OUTER APPLY (SELECT TOP (1) CAST(CONCAT(o.PeriodYear, '-', RIGHT(CONCAT('0', o.PeriodMonth), 2)) AS char(7)) AS CorrectionPeriod
                 FROM fin.JournalEntry AS e JOIN fin.VatEntry AS o ON o.EntryId = e.ReversalOfId
                 WHERE v.IsReversal = 1 AND e.Id = v.EntryId AND o.PeriodYear IS NOT NULL
                   AND DATEFROMPARTS(o.PeriodYear, o.PeriodMonth, 1) < @From
                 ORDER BY o.PeriodYear, o.PeriodMonth) AS c
    WHERE v.CompanyId = @CompanyId AND v.ExigibilityDate BETWEEN @From AND @To
    GROUP BY v.PartnerId, v.PartnerFiscalCode, v.PartnerCountryCode, v.OperationTypeCode, v.VatRatePercent, p.PartnerType, v.IsSpecialRegime,
        CASE WHEN v.SourceDocumentType IN ('Sales.FiscalReceipt', 'Pos.Receipt') THEN 1 ELSE 0 END, c.CorrectionPeriod
    ORDER BY v.OperationTypeCode, v.PartnerFiscalCode;
END;
