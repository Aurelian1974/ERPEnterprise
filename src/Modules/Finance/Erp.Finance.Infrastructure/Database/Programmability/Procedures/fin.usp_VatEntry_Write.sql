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
    @Rows                nvarchar(max),
    @CreditedInvoiceId   bigint = NULL
AS
BEGIN
    -- Randurile registrului de TVA ale unui document, odata cu nota lui (C4 3.1, decizia 2; @EntryId NULL numai din fin.usp_VatEntry_WriteWithoutEntry, R211):
    -- JSON [{operationTypeCode, vatRateCode, vatRatePercent, baseRon, vatRon, deductionPercent, deductibleVatRon, isVatOnCollection, isProrata,
    -- isSpecialRegime, partnerFiscalCode, documentNumber, documentDate}] (procentul de deducere, marcajul pro-rata si regimul special art. 311-312, C4.4b; art. 298, 300 Cod fiscal; la factura de furnizor,
    -- TVA-ul dedus ca suma si TVA la incasare pe rand, R209; lipsa lui isVatOnCollection = marcajul documentului), cu datele partenerului
    -- copiate acum; randurile deconturilor de cheltuieli au furnizorul si bonul pe linie (C4.1b), cautat dupa codul fiscal. Statusul e-Factura
    -- (1 in e-Factura, 2 lipsa) e al documentului. Factura cu TVA la incasare nu are perioada (neexigibila). @Direction (VatEntry.Direction): 1 vanzari, 2 cumparari.
    -- La factura de vanzare, isVatOnCollection vine pe rand (R207: randul fara TVA e exigibil la data facturii). Daca partida ei e proportionala (fara randuri
    -- pe cote, de dinainte de R207), incasarile fac exigibila toata baza ei, deci toate randurile raman amanate, ca la inregistrarea partidei. La fel nota de credit
    -- a unei asemenea facturi (@CreditedInvoiceId sau partida notei, cand exista), si cand nota nu are TVA sau se conteaza inaintea partidei ei: baza ei se scade
    -- din baza facturii la inchidere (fin.ufn_OpenItemCreditedVat), iar ce depaseste baza ramasa o face exigibila fin.usp_VatCashEntry_CreditNote.
    -- Factura veche fara TVA (integral scutita) nu are partida proportionala, dar randul ei fara TVA a ramas amanat in registru: si al notei ramane, altfel in
    -- declaratie ar intra numai baza cu minus.
    -- Cifre (SP-29): fin.OpenItem.Role 1 = client; Kind 1 = factura, 3 = factura de avans, 4 = nota de debit, 6 = sold initial.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @IsProportional bit = 0;
    IF @Direction = 1 AND @IsVatOnCollection = 1
    BEGIN
        -- Facturile creditate, intr-un pas al lor: fiecare cautare merge pe documentul ei (UX_OpenItem_Source, IX_VatEntry_Source).
        DECLARE @Credited TABLE (SourceDocumentId bigint PRIMARY KEY);
        INSERT INTO @Credited (SourceDocumentId)
        SELECT @CreditedInvoiceId WHERE @CreditedInvoiceId IS NOT NULL
        UNION
        SELECT i.SourceDocumentId
        FROM fin.OpenItem AS o JOIN fin.OpenItem AS i ON i.Id = o.ReversalOfId
        WHERE o.SourceDocumentType = @SourceDocumentType AND o.SourceDocumentId = @SourceDocumentId AND o.Role = 1 AND o.CompanyId = @CompanyId
          AND i.SourceDocumentType = @SourceDocumentType AND i.CompanyId = @CompanyId;

        IF EXISTS (SELECT 1 FROM fin.OpenItem AS o
                   WHERE o.SourceDocumentType = @SourceDocumentType AND o.SourceDocumentId = @SourceDocumentId AND o.Role = 1 AND o.CompanyId = @CompanyId
                     AND o.IsVatOnCollection = 1 AND o.VatOnCollectionRon <> 0 AND NOT EXISTS (SELECT 1 FROM fin.OpenItemVat AS v WHERE v.OpenItemId = o.Id))
           OR EXISTS (SELECT 1 FROM @Credited AS c
                      JOIN fin.OpenItem AS i ON i.SourceDocumentType = @SourceDocumentType AND i.SourceDocumentId = c.SourceDocumentId
                      WHERE i.Role = 1 AND i.CompanyId = @CompanyId AND i.IsVatOnCollection = 1 AND i.Kind IN (1, 3, 4, 6) AND i.VatOnCollectionRon <> 0
                        AND NOT EXISTS (SELECT 1 FROM fin.OpenItemVat AS w WHERE w.OpenItemId = i.Id))
           OR EXISTS (SELECT 1 FROM @Credited AS c
                      JOIN fin.VatEntry AS e ON e.SourceDocumentType = @SourceDocumentType AND e.SourceDocumentId = c.SourceDocumentId
                      WHERE e.CompanyId = @CompanyId AND e.IsVatOnCollection = 1 AND e.VatRon = 0 AND e.ParentVatEntryId IS NULL AND e.ExigibilityDate IS NULL)
            SET @IsProportional = 1;
    END;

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
    CROSS APPLY (SELECT CASE WHEN @IsProportional = 1 THEN 1 ELSE ISNULL(j.IsVatOnCollection, @IsVatOnCollection) END AS OnCollection) AS c
    LEFT JOIN core.Partner AS p ON p.Id = @PartnerId
    OUTER APPLY (SELECT TOP (1) x.Id, x.Name, x.CountryCode FROM core.Partner AS x
                 WHERE @PartnerId IS NULL AND j.PartnerFiscalCode IS NOT NULL AND x.FiscalCode = j.PartnerFiscalCode ORDER BY x.Id) AS f;
END;
