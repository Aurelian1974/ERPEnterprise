CREATE OR ALTER PROCEDURE fin.usp_VatEntry_Write
    @CompanyId           int,
    @EntryId             bigint = NULL,
    @SourceDocumentType  varchar(50),
    @SourceDocumentId    bigint,
    @DocumentNumber      nvarchar(50),
    @DocumentDate        date,
    @Direction           tinyint,
    @PartnerId           int = NULL,
    @ExigibilityDate     date = NULL,
    @IsVatOnCollection   bit = 0,
    @EInvoiceStatus      tinyint = NULL,
    @Rows                nvarchar(max)
AS
BEGIN
    -- Randurile registrului de TVA ale unui document, odata cu nota lui (C4 3.1, decizia 2; @EntryId NULL numai din fin.usp_VatEntry_WriteWithoutEntry, R211):
    -- JSON [{operationTypeCode, vatRateCode, vatRatePercent, baseRon, vatRon, deductionPercent, deductibleVatRon, isVatOnCollection, isProrata,
    -- isSpecialRegime, partnerFiscalCode, documentNumber, documentDate}] (procentul de deducere, marcajul pro-rata si regimul special art. 311-312, C4.4b; art. 298, 300 Cod fiscal; la factura de furnizor,
    -- TVA-ul dedus ca suma si TVA la incasare pe rand, R209; lipsa lui isVatOnCollection = marcajul documentului), cu datele partenerului
    -- copiate acum; randurile deconturilor de cheltuieli au furnizorul si bonul pe linie (C4.1b), cautat dupa codul fiscal. Statusul e-Factura
    -- (1 in e-Factura, 2 lipsa) e al documentului. Factura cu TVA la incasare nu are perioada (neexigibila). @Direction (VatEntry.Direction): 1 vanzari, 2 cumparari.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO fin.VatEntry (CompanyId, EntryId, SourceDocumentType, SourceDocumentId, DocumentNumber, DocumentDate, Direction, PartnerId, PartnerFiscalCode,
        PartnerCountryCode, PartnerName, OperationTypeCode, VatRateCode, VatRatePercent, BaseRon, VatRon, ExigibilityDate, PeriodYear, PeriodMonth, IsVatOnCollection,
        IsReversal, DeductionPercent, DeductibleVatRon, IsProrata, EInvoiceStatus, IsSpecialRegime)
    SELECT @CompanyId, @EntryId, @SourceDocumentType, @SourceDocumentId, ISNULL(j.DocumentNumber, ISNULL(@DocumentNumber, N'')), ISNULL(j.DocumentDate, @DocumentDate),
        @Direction, ISNULL(@PartnerId, f.Id), ISNULL(j.PartnerFiscalCode, p.FiscalCode),
        CASE WHEN j.PartnerFiscalCode IS NOT NULL THEN ISNULL(f.CountryCode, 'RO') ELSE p.CountryCode END, ISNULL(p.Name, f.Name), j.OperationTypeCode, j.VatRateCode, j.VatRatePercent, j.BaseRon, j.VatRon,
        CASE WHEN c.OnCollection = 1 THEN NULL ELSE @ExigibilityDate END,
        CASE WHEN c.OnCollection = 1 THEN NULL ELSE YEAR(@ExigibilityDate) END, CASE WHEN c.OnCollection = 1 THEN NULL ELSE MONTH(@ExigibilityDate) END,
        c.OnCollection, CASE WHEN j.VatRon < 0 OR j.BaseRon < 0 THEN 1 ELSE 0 END, ISNULL(j.DeductionPercent, 100), j.DeductibleVatRon, ISNULL(j.IsProrata, 0),
        @EInvoiceStatus, ISNULL(j.IsSpecialRegime, 0)
    FROM OPENJSON(@Rows) WITH (OperationTypeCode nvarchar(20) '$.operationTypeCode', VatRateCode nvarchar(10) '$.vatRateCode',
        VatRatePercent decimal(5,2) '$.vatRatePercent', BaseRon decimal(19,2) '$.baseRon', VatRon decimal(19,2) '$.vatRon',
        DeductionPercent decimal(5,2) '$.deductionPercent', DeductibleVatRon decimal(19,2) '$.deductibleVatRon', IsVatOnCollection bit '$.isVatOnCollection',
        IsProrata bit '$.isProrata', IsSpecialRegime bit '$.isSpecialRegime', PartnerFiscalCode nvarchar(30) '$.partnerFiscalCode',
        DocumentNumber nvarchar(50) '$.documentNumber', DocumentDate date '$.documentDate') AS j
    CROSS APPLY (SELECT ISNULL(j.IsVatOnCollection, @IsVatOnCollection) AS OnCollection) AS c
    LEFT JOIN core.Partner AS p ON p.Id = @PartnerId
    OUTER APPLY (SELECT TOP (1) x.Id, x.Name, x.CountryCode FROM core.Partner AS x
                 WHERE @PartnerId IS NULL AND j.PartnerFiscalCode IS NOT NULL AND x.FiscalCode = j.PartnerFiscalCode ORDER BY x.Id) AS f;
END;
