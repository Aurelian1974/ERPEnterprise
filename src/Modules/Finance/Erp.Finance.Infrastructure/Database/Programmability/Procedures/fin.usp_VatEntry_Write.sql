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
    -- isSpecialRegime, partnerFiscalCode, documentNumber, documentDate, creditedBases: [{invoiceId, baseRon}]}] (procentul de deducere, marcajul pro-rata si regimul special art. 311-312, C4.4b; art. 298, 300 Cod fiscal; la factura de furnizor,
    -- TVA-ul dedus ca suma si TVA la incasare pe rand, R209; lipsa lui isVatOnCollection = marcajul documentului), cu datele partenerului
    -- copiate acum; randurile deconturilor de cheltuieli au furnizorul si bonul pe linie (C4.1b), cautat dupa codul fiscal. Statusul e-Factura
    -- (1 in e-Factura, 2 lipsa) e al documentului. Factura cu TVA la incasare nu are perioada (neexigibila). @Direction (VatEntry.Direction): 1 vanzari, 2 cumparari.
    -- La factura de vanzare, isVatOnCollection vine pe rand (R207: randul fara TVA e exigibil la data facturii). Daca partida ei e proportionala (fara randuri
    -- pe cote, de dinainte de R207), incasarile fac exigibila toata baza ei, deci toate randurile raman amanate, ca la inregistrarea partidei. La fel nota de credit
    -- a unei asemenea facturi (@CreditedInvoiceId sau partida notei, cand exista), si cand nota nu are TVA sau se conteaza inaintea partidei ei: baza ei se scade
    -- din baza facturii la inchidere (fin.ufn_OpenItemCreditedVat), iar ce depaseste baza ramasa o face exigibila partida notei (ProportionalCreditVat).
    -- Factura veche fara TVA (integral scutita) nu are partida proportionala, dar randul ei fara TVA a ramas amanat in registru: si al notei ramane, altfel in
    -- declaratie ar intra numai baza cu minus.
    -- Nota pe mai multe facturi (R160): amanarea se hotaraste pe baza fiecarei facturi (creditedBases, numai la randul fara TVA). Partea facturilor proportionale
    -- asteapta incasarea lor, iar a celorlalte e exigibila la data notei, pe un rand al ei: nicio incasare nu o mai face exigibila (nu e pe partida lor, R207).
    -- SP-07, exceptie: @Rows a ramas JSON, cu bazele creditate in randul lor; forma listelor structurate se hotaraste la R201 (b).
    -- Cifre (SP-29): fin.OpenItem.Role 1 = client; Kind 1 = factura, 3 = factura de avans, 4 = nota de debit, 6 = sold initial.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @IsProportional bit = 0;
    DECLARE @Credited TABLE (SourceDocumentId bigint PRIMARY KEY, IsProportional bit NOT NULL DEFAULT 0);
    IF @Direction = 1 AND @IsVatOnCollection = 1
    BEGIN
        -- Facturile creditate, intr-un pas al lor: fiecare cautare merge pe documentul ei (UX_OpenItem_Source, IX_VatEntry_Source).
        INSERT INTO @Credited (SourceDocumentId)
        SELECT @CreditedInvoiceId WHERE @CreditedInvoiceId IS NOT NULL
        UNION
        SELECT b.InvoiceId
        FROM OPENJSON(@Rows) WITH (CreditedBases nvarchar(max) '$.creditedBases' AS JSON) AS j
        CROSS APPLY OPENJSON(j.CreditedBases) WITH (InvoiceId bigint '$.invoiceId') AS b
        WHERE b.InvoiceId IS NOT NULL
        UNION
        SELECT i.SourceDocumentId
        FROM fin.OpenItem AS o JOIN fin.OpenItem AS i ON i.Id = o.ReversalOfId
        WHERE o.SourceDocumentType = @SourceDocumentType AND o.SourceDocumentId = @SourceDocumentId AND o.Role = 1 AND o.CompanyId = @CompanyId
          AND i.SourceDocumentType = @SourceDocumentType AND i.CompanyId = @CompanyId;

        UPDATE c SET IsProportional = 1
        FROM @Credited AS c
        WHERE EXISTS (SELECT 1 FROM fin.OpenItem AS i
                      WHERE i.SourceDocumentType = @SourceDocumentType AND i.SourceDocumentId = c.SourceDocumentId AND i.Role = 1 AND i.CompanyId = @CompanyId
                        AND i.IsVatOnCollection = 1 AND i.Kind IN (1, 3, 4, 6) AND i.VatOnCollectionRon <> 0
                        AND NOT EXISTS (SELECT 1 FROM fin.OpenItemVat AS w WHERE w.OpenItemId = i.Id))
           OR EXISTS (SELECT 1 FROM fin.VatEntry AS e
                      WHERE e.SourceDocumentType = @SourceDocumentType AND e.SourceDocumentId = c.SourceDocumentId AND e.CompanyId = @CompanyId
                        AND e.IsVatOnCollection = 1 AND e.VatRon = 0 AND e.ParentVatEntryId IS NULL AND e.ExigibilityDate IS NULL);

        IF EXISTS (SELECT 1 FROM @Credited WHERE IsProportional = 1)
           OR EXISTS (SELECT 1 FROM fin.OpenItem AS o
                      WHERE o.SourceDocumentType = @SourceDocumentType AND o.SourceDocumentId = @SourceDocumentId AND o.Role = 1 AND o.CompanyId = @CompanyId
                        AND o.IsVatOnCollection = 1 AND o.VatOnCollectionRon <> 0 AND NOT EXISTS (SELECT 1 FROM fin.OpenItemVat AS v WHERE v.OpenItemId = o.Id))
            SET @IsProportional = 1;
    END;

    INSERT INTO fin.VatEntry (CompanyId, EntryId, SourceDocumentType, SourceDocumentId, DocumentNumber, DocumentDate, Direction, PartnerId, PartnerFiscalCode,
        PartnerCountryCode, PartnerName, OperationTypeCode, VatRateCode, VatRatePercent, BaseRon, VatRon, ExigibilityDate, PeriodYear, PeriodMonth, IsVatOnCollection,
        IsReversal, DeductionPercent, DeductibleVatRon, IsProrata, EInvoiceStatus, IsSpecialRegime)
    SELECT @CompanyId, @EntryId, @SourceDocumentType, @SourceDocumentId, ISNULL(j.DocumentNumber, ISNULL(@DocumentNumber, N'')), ISNULL(j.DocumentDate, @DocumentDate),
        @Direction, ISNULL(@PartnerId, f.Id), ISNULL(j.PartnerFiscalCode, p.FiscalCode),
        CASE WHEN j.PartnerFiscalCode IS NOT NULL THEN ISNULL(f.CountryCode, 'RO') ELSE p.CountryCode END, ISNULL(p.Name, f.Name), j.OperationTypeCode, j.VatRateCode, j.VatRatePercent, c.BaseRon, j.VatRon,
        CASE WHEN c.OnCollection = 1 THEN NULL ELSE @ExigibilityDate END,
        CASE WHEN c.OnCollection = 1 THEN NULL ELSE YEAR(@ExigibilityDate) END, CASE WHEN c.OnCollection = 1 THEN NULL ELSE MONTH(@ExigibilityDate) END,
        c.OnCollection, CASE WHEN j.VatRon < 0 OR c.BaseRon < 0 THEN 1 ELSE 0 END, ISNULL(j.DeductionPercent, 100), j.DeductibleVatRon, ISNULL(j.IsProrata, 0),
        @EInvoiceStatus, ISNULL(j.IsSpecialRegime, 0)
    FROM OPENJSON(@Rows) WITH (OperationTypeCode nvarchar(20) '$.operationTypeCode', VatRateCode nvarchar(10) '$.vatRateCode',
        VatRatePercent decimal(5,2) '$.vatRatePercent', BaseRon decimal(19,2) '$.baseRon', VatRon decimal(19,2) '$.vatRon',
        DeductionPercent decimal(5,2) '$.deductionPercent', DeductibleVatRon decimal(19,2) '$.deductibleVatRon', IsVatOnCollection bit '$.isVatOnCollection',
        IsProrata bit '$.isProrata', IsSpecialRegime bit '$.isSpecialRegime', PartnerFiscalCode nvarchar(30) '$.partnerFiscalCode',
        DocumentNumber nvarchar(50) '$.documentNumber', DocumentDate date '$.documentDate', CreditedBases nvarchar(max) '$.creditedBases' AS JSON) AS j
    -- Baza exigibila la data notei din randul amanat: a facturilor care nu sunt proportionale (R160).
    OUTER APPLY (SELECT SUM(b.BaseRon) AS BaseRon
                 FROM OPENJSON(j.CreditedBases) WITH (InvoiceId bigint '$.invoiceId', BaseRon decimal(19,2) '$.baseRon') AS b
                 WHERE @IsProportional = 1 AND NOT EXISTS (SELECT 1 FROM @Credited AS x WHERE x.SourceDocumentId = b.InvoiceId AND x.IsProportional = 1)) AS due
    CROSS APPLY (SELECT CASE WHEN @IsProportional = 1 THEN 1 ELSE ISNULL(j.IsVatOnCollection, @IsVatOnCollection) END AS OnCollection, j.BaseRon - ISNULL(due.BaseRon, 0) AS BaseRon
                 WHERE due.BaseRon IS NULL OR due.BaseRon <> j.BaseRon
                 UNION ALL
                 SELECT 0, due.BaseRon WHERE due.BaseRon <> 0) AS c
    LEFT JOIN core.Partner AS p ON p.Id = @PartnerId
    OUTER APPLY (SELECT TOP (1) x.Id, x.Name, x.CountryCode FROM core.Partner AS x
                 WHERE @PartnerId IS NULL AND j.PartnerFiscalCode IS NOT NULL AND x.FiscalCode = j.PartnerFiscalCode ORDER BY x.Id) AS f;
END;
