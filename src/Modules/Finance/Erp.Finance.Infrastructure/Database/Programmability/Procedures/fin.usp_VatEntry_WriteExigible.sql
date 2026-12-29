CREATE OR ALTER PROCEDURE fin.usp_VatEntry_WriteExigible
    @CompanyId           int,
    @EntryId             bigint = NULL,
    @SourceDocumentType  varchar(50),
    @SourceDocumentId    bigint,
    @ExigibilityDate     date,
    @BaseRon             decimal(19,2),
    @VatRon              decimal(19,2),
    @Components          fin.VatRateAmountList READONLY
AS
BEGIN
    -- Partea devenita exigibila a unei facturi cu TVA la incasare (C4 3.1, C4-A3): randuri copil ale randurilor neexigibile ale facturii, in
    -- perioada incasarii sau platii. @Components (R207): partea exigibila pe tip de operatiune si cota, socotita de decontare (F3 3.7, CollectionVatLedger):
    -- cate un rand copil pe randul cu aceeasi cheie; cheia care lipseste din registru e refuzata (51866), ca TVA-ul de pe 4427 / 4426 sa nu ramana fara rand
    -- in declaratii. Documentul fara niciun rand amanat nu are ce primi.
    -- Cu @Components gol (partidele proportionale, de dinainte de R207 sau trimise numai cu totaluri), baza si TVA-ul se impart aici, proportional cu TVA-ul
    -- randurilor (diferenta de rotunjire pe primul rand), iar restul antetului e despre ele.
    -- Factura de furnizor (randuri cu DeductibleVatRon, R209): @VatRon e numai TVA-ul dedus (cel de pe 4428), iar randurile tin de factura impreuna cu
    -- notele ei de credit (fin.fn_VatOnCollectionDocuments). Cat e exigibil din fiecare rand se socoteste numai din starea lor de acum, iar procedura scrie
    -- diferenta fata de ce s-a scris deja, deci ordinea platilor, a notelor si a desfacerilor nu schimba rezultatul:
    -- 1) cand tot TVA-ul dedus al facturii si al notelor a devenit exigibil, fiecare rand e exigibil integral: registrul are exact documentele, si la note pe
    --    alta cota sau cu alta deducere decat media facturii;
    -- 2) altfel, randurile fiecarui document au aceeasi parte din baza, din TVA si din TVA-ul dedus: TVA-ul exigibil al documentului (evenimentele lui),
    --    impartit la tot TVA-ul lui dedus. Restul de rotunjire merge pe randul cu TVA-ul dedus cel mai mare (si pe TVA-ul lui, cand e dedus integral).
    -- Cu @VatRon = 0 numai socoteste din nou, din stare: nota de credit cu TVA-ul exact cat neexigibilul ramas nu face nimic exigibil, dar epuizeaza TVA-ul de
    -- amanat (cazul 1); randurile primesc data ultimei parti exigibile, daca e dupa data notei. Fara nimic exigibil, nu scrie nimic.
    -- Randurile facturii se blocheaza intai, apoi ale notelor, ca doua plati contate deodata sa nu citeasca aceleasi randuri copil (SP-16).
    -- Documentul fara TVA dedus de amanat (0 pe 4428) nu are eveniment, deci nici ce imparti; nota unei facturi dinainte de R209 (randuri fara
    -- DeductibleVatRon) se imparte singura.
    -- @EntryId NULL: evenimentul fara TVA exigibil nu are nota contabila (fin.usp_VatEntry_WriteExigibleBase); toate randurile lui se leaga de nota documentului,
    -- si cele ale facturii scrise la nota ei de credit: cat a facut exigibil un document se citeste dupa documentul notei contabile, iar aici nu e nimic.
    -- Cifre (SP-29): RoundingMode 1 = jumatatea departe de zero (politica implicita).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Produsul cu ponderea are 11 zecimale: se taie la 10 (ROUND cu trunchiere), ca functia sa nu rotunjeasca de doua ori.

    IF @EntryId IS NULL
        SELECT @EntryId = MIN(EntryId) FROM fin.VatEntry
        WHERE CompanyId = @CompanyId AND SourceDocumentType = @SourceDocumentType AND SourceDocumentId = @SourceDocumentId AND IsVatOnCollection = 1 AND ParentVatEntryId IS NULL;

    DECLARE @Rows TABLE (ParentId bigint PRIMARY KEY, Rn int, BaseRon decimal(19,2), VatRon decimal(19,2), DeductibleVatRon decimal(19,2));
    IF EXISTS (SELECT 1 FROM @Components)
    BEGIN
        DECLARE @Keys TABLE (ParentId bigint, OperationTypeCode nvarchar(20), VatRateCode nvarchar(10), HasDeductibleVat bit, PRIMARY KEY (OperationTypeCode, VatRateCode));
        INSERT INTO @Keys (ParentId, OperationTypeCode, VatRateCode, HasDeductibleVat)
        SELECT MIN(Id), OperationTypeCode, VatRateCode, CASE WHEN MIN(DeductibleVatRon) IS NULL THEN 0 ELSE 1 END
        FROM fin.VatEntry
        WHERE CompanyId = @CompanyId AND SourceDocumentType = @SourceDocumentType AND SourceDocumentId = @SourceDocumentId AND IsVatOnCollection = 1
          AND ParentVatEntryId IS NULL AND ExigibilityDate IS NULL
        GROUP BY OperationTypeCode, VatRateCode;

        IF @@ROWCOUNT > 0
        BEGIN
            IF EXISTS (SELECT 1 FROM @Components AS d
                       WHERE NOT EXISTS (SELECT 1 FROM @Keys AS k WHERE k.OperationTypeCode = d.OperationTypeCode AND k.VatRateCode = d.VatRateCode))
                THROW 51866, N'TVA-ul devenit exigibil are o cotă care lipsește din rândurile documentului din registrul de TVA.', 1;

            INSERT INTO @Rows (ParentId, BaseRon, VatRon, DeductibleVatRon)
            SELECT k.ParentId, d.BaseRon, d.VatRon, CASE WHEN k.HasDeductibleVat = 1 THEN d.VatOnCollectionRon END
            FROM @Components AS d JOIN @Keys AS k ON k.OperationTypeCode = d.OperationTypeCode AND k.VatRateCode = d.VatRateCode;
        END;
    END
    ELSE IF EXISTS (SELECT 1 FROM fin.VatEntry
               WHERE CompanyId = @CompanyId AND SourceDocumentType = @SourceDocumentType AND SourceDocumentId = @SourceDocumentId AND IsVatOnCollection = 1
                 AND ParentVatEntryId IS NULL AND ExigibilityDate IS NULL AND DeductibleVatRon IS NOT NULL)
    BEGIN
        DECLARE @Documents TABLE (DocumentType varchar(50), DocumentId bigint, IsInvoice bit, IsOwn bit, DeductibleVatRon decimal(19,2), ExigibleVatRon decimal(19,2));
        INSERT INTO @Documents (DocumentType, DocumentId, IsInvoice, IsOwn)
        SELECT SourceDocumentType, SourceDocumentId, IsInvoice, IsOwn FROM fin.fn_VatOnCollectionDocuments(@CompanyId, @SourceDocumentType, @SourceDocumentId);
        IF @@ROWCOUNT = 0
            INSERT INTO @Documents (DocumentType, DocumentId, IsInvoice, IsOwn) VALUES (@SourceDocumentType, @SourceDocumentId, 1, 1);

        DECLARE @Lines TABLE (Id bigint PRIMARY KEY, DocumentType varchar(50), DocumentId bigint, BaseRon decimal(19,2), VatRon decimal(19,2), DeductibleVatRon decimal(19,2));
        INSERT INTO @Lines (Id, DocumentType, DocumentId, BaseRon, VatRon, DeductibleVatRon)
        SELECT v.Id, d.DocumentType, d.DocumentId, v.BaseRon, v.VatRon, v.DeductibleVatRon
        FROM @Documents AS d
        JOIN fin.VatEntry AS v WITH (UPDLOCK, ROWLOCK) ON v.SourceDocumentType = d.DocumentType AND v.SourceDocumentId = d.DocumentId
        WHERE d.IsInvoice = 1 AND v.CompanyId = @CompanyId AND v.IsVatOnCollection = 1 AND v.ParentVatEntryId IS NULL AND v.ExigibilityDate IS NULL
          AND v.DeductibleVatRon IS NOT NULL;
        INSERT INTO @Lines (Id, DocumentType, DocumentId, BaseRon, VatRon, DeductibleVatRon)
        SELECT v.Id, d.DocumentType, d.DocumentId, v.BaseRon, v.VatRon, v.DeductibleVatRon
        FROM @Documents AS d
        JOIN fin.VatEntry AS v WITH (UPDLOCK, ROWLOCK) ON v.SourceDocumentType = d.DocumentType AND v.SourceDocumentId = d.DocumentId
        WHERE d.IsInvoice = 0 AND v.CompanyId = @CompanyId AND v.IsVatOnCollection = 1 AND v.ParentVatEntryId IS NULL AND v.ExigibilityDate IS NULL
          AND v.DeductibleVatRon IS NOT NULL;

        -- Ce s-a scris pana acum pe fiecare rand si, pe documentul evenimentului (nota lui contabila), cat TVA dedus a facut exigibil fiecare document.
        DECLARE @Written TABLE (ParentId bigint PRIMARY KEY, BaseRon decimal(19,2), VatRon decimal(19,2), DeductibleVatRon decimal(19,2), LastDate date);
        INSERT INTO @Written (ParentId, BaseRon, VatRon, DeductibleVatRon, LastDate)
        SELECT l.Id, ISNULL(SUM(c.BaseRon), 0), ISNULL(SUM(c.VatRon), 0), ISNULL(SUM(c.DeductibleVatRon), 0), MAX(c.ExigibilityDate)
        FROM @Lines AS l
        LEFT JOIN fin.VatEntry AS c ON c.ParentVatEntryId = l.Id
        GROUP BY l.Id;
        UPDATE d SET DeductibleVatRon = ISNULL(l.Amount, 0), ExigibleVatRon = ISNULL(e.Amount, 0) + CASE WHEN d.IsOwn = 1 THEN @VatRon ELSE 0 END
        FROM @Documents AS d
        OUTER APPLY (SELECT SUM(x.DeductibleVatRon) AS Amount FROM @Lines AS x WHERE x.DocumentType = d.DocumentType AND x.DocumentId = d.DocumentId) AS l
        OUTER APPLY (SELECT SUM(c.DeductibleVatRon) AS Amount
                     FROM @Lines AS x
                     JOIN fin.VatEntry AS c ON c.ParentVatEntryId = x.Id
                     JOIN fin.JournalEntry AS j ON j.Id = c.EntryId
                     WHERE j.SourceDocumentType = d.DocumentType AND j.SourceDocumentId = d.DocumentId) AS e;
        IF @VatRon = 0
            SELECT @ExigibilityDate = MAX(x.LastDate) FROM @Written AS x HAVING MAX(x.LastDate) > @ExigibilityDate;

        IF EXISTS (SELECT 1 FROM @Documents WHERE ExigibleVatRon <> 0) AND (SELECT SUM(DeductibleVatRon - ExigibleVatRon) FROM @Documents) = 0
            INSERT INTO @Rows (ParentId, BaseRon, VatRon, DeductibleVatRon)
            SELECT l.Id, l.BaseRon - w.BaseRon, l.VatRon - w.VatRon, l.DeductibleVatRon - w.DeductibleVatRon
            FROM @Lines AS l JOIN @Written AS w ON w.ParentId = l.Id;
        ELSE
        BEGIN
            DECLARE @Targets TABLE (ParentId bigint PRIMARY KEY, Rn int, BaseRon decimal(19,2), VatRon decimal(19,2), DeductibleVatRon decimal(19,2), RestRon decimal(19,2));
            INSERT INTO @Targets (ParentId, Rn, BaseRon, VatRon, DeductibleVatRon, RestRon)
            SELECT l.Id, ROW_NUMBER() OVER (PARTITION BY l.DocumentType, l.DocumentId ORDER BY ABS(l.DeductibleVatRon) DESC, l.Id), ISNULL(b.Amount, 0), ISNULL(t.Amount, 0),
                ISNULL(v.Amount, 0), d.ExigibleVatRon - SUM(ISNULL(v.Amount, 0)) OVER (PARTITION BY l.DocumentType, l.DocumentId)
            FROM @Lines AS l
            JOIN @Documents AS d ON d.DocumentType = l.DocumentType AND d.DocumentId = l.DocumentId
            OUTER APPLY (SELECT CAST(rnd.Amount AS decimal(19,2)) AS Amount
                         FROM core.fn_RoundMagnitude(ISNULL(TRY_CAST(l.BaseRon AS decimal(15,2)) * TRY_CAST(d.ExigibleVatRon AS decimal(14,2)) / NULLIF(d.DeductibleVatRon, 0), l.BaseRon * d.ExigibleVatRon / NULLIF(d.DeductibleVatRon, 0)), @AmountDecimals, @RoundingMode) AS rnd) AS b
            OUTER APPLY (SELECT CAST(rnd.Amount AS decimal(19,2)) AS Amount
                         FROM core.fn_RoundMagnitude(ISNULL(TRY_CAST(l.VatRon AS decimal(15,2)) * TRY_CAST(d.ExigibleVatRon AS decimal(14,2)) / NULLIF(d.DeductibleVatRon, 0), l.VatRon * d.ExigibleVatRon / NULLIF(d.DeductibleVatRon, 0)), @AmountDecimals, @RoundingMode) AS rnd) AS t
            OUTER APPLY (SELECT CAST(rnd.Amount AS decimal(19,2)) AS Amount
                         FROM core.fn_RoundMagnitude(ISNULL(TRY_CAST(l.DeductibleVatRon AS decimal(15,2)) * TRY_CAST(d.ExigibleVatRon AS decimal(14,2)) / NULLIF(d.DeductibleVatRon, 0), l.DeductibleVatRon * d.ExigibleVatRon / NULLIF(d.DeductibleVatRon, 0)), @AmountDecimals, @RoundingMode) AS rnd) AS v;
            INSERT INTO @Rows (ParentId, BaseRon, VatRon, DeductibleVatRon)
            SELECT l.Id, t.BaseRon - w.BaseRon, t.VatRon + CASE WHEN t.Rn = 1 AND l.VatRon = l.DeductibleVatRon THEN t.RestRon ELSE 0 END - w.VatRon,
                t.DeductibleVatRon + CASE WHEN t.Rn = 1 THEN t.RestRon ELSE 0 END - w.DeductibleVatRon
            FROM @Lines AS l JOIN @Targets AS t ON t.ParentId = l.Id JOIN @Written AS w ON w.ParentId = l.Id;
        END;
        DELETE FROM @Rows WHERE BaseRon = 0 AND VatRon = 0 AND DeductibleVatRon = 0;
    END
    ELSE IF @VatRon <> 0 OR @BaseRon <> 0
    BEGIN
        DECLARE @Parents TABLE (Id bigint, Share decimal(19,10), Rn int);
        INSERT INTO @Parents
        SELECT Id, CASE WHEN SUM(VatRon) OVER () = 0 THEN 1.0 / COUNT(*) OVER () ELSE VatRon / SUM(VatRon) OVER () END, ROW_NUMBER() OVER (ORDER BY Id)
        FROM fin.VatEntry
        WHERE CompanyId = @CompanyId AND SourceDocumentType = @SourceDocumentType AND SourceDocumentId = @SourceDocumentId AND IsVatOnCollection = 1
          AND ParentVatEntryId IS NULL AND ExigibilityDate IS NULL;

        INSERT INTO @Rows (ParentId, Rn, BaseRon, VatRon)
        SELECT Id, Rn, (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(ROUND(@BaseRon * Share, 10, 1), @AmountDecimals, @RoundingMode) AS rnd), (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(ROUND(@VatRon * Share, 10, 1), @AmountDecimals, @RoundingMode) AS rnd) FROM @Parents;
        UPDATE @Rows SET BaseRon = BaseRon + (@BaseRon - (SELECT SUM(BaseRon) FROM @Rows)), VatRon = VatRon + (@VatRon - (SELECT SUM(VatRon) FROM @Rows)) WHERE Rn = 1;
    END;

    INSERT INTO fin.VatEntry (CompanyId, EntryId, SourceDocumentType, SourceDocumentId, DocumentNumber, DocumentDate, Direction, PartnerId, PartnerFiscalCode,
        PartnerCountryCode, PartnerName, OperationTypeCode, VatRateCode, VatRatePercent, BaseRon, VatRon, ExigibilityDate, PeriodYear, PeriodMonth, IsVatOnCollection,
        ParentVatEntryId, DeductionPercent, DeductibleVatRon, IsReversal, IsProrata, EInvoiceStatus, IsSpecialRegime)
    SELECT p.CompanyId, @EntryId, p.SourceDocumentType, p.SourceDocumentId, p.DocumentNumber, p.DocumentDate, p.Direction, p.PartnerId, p.PartnerFiscalCode,
        p.PartnerCountryCode, p.PartnerName, p.OperationTypeCode, p.VatRateCode, p.VatRatePercent, r.BaseRon, r.VatRon, @ExigibilityDate, YEAR(@ExigibilityDate),
        MONTH(@ExigibilityDate), 1, p.Id, p.DeductionPercent, r.DeductibleVatRon, CASE WHEN r.VatRon < 0 THEN 1 ELSE 0 END,
        p.IsProrata, p.EInvoiceStatus, p.IsSpecialRegime
    FROM @Rows AS r JOIN fin.VatEntry AS p ON p.Id = r.ParentId;
END;
