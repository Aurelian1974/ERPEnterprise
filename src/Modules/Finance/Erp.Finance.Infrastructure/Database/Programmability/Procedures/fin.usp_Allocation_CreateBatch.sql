CREATE OR ALTER PROCEDURE fin.usp_Allocation_CreateBatch
    @CompanyId   int,
    @Allocations fin.AllocationList READONLY,
    @Corrections fin.FxCorrectionList READONLY,
    @UserId      int
AS
BEGIN
    -- Un lot de alocari (02.02, F3 3.3, 3.7, 7), in tranzactia apelantului. Partidele atinse, si numai ele (FORCESEEK: la o tabela mica planul ar citi-o toata,
    -- cu blocarea fiecarui rand), se blocheaza in ordinea Id-urilor (SP-16), apoi:
    -- debit cu credit (51401), acelasi partener, rol si firma in afara compensarii (51402), monede diferite doar cu curs incrucisat (51418),
    -- totalul pe partida nu depaseste restul, pe fiecare parte (51403). Sumele pe parti, valorile contabile in lei, cursul incrucisat si
    -- diferenta de curs vin calculate de FxCalculator (F4 4.1) pe partidele blocate inainte; procedura scrie alocarile, scade restul si
    -- valoarea lui in lei pe ambele partide si scrie fin.FxDifference (F4 3.2). TVA-ul
    -- exigibil (3.7) se calculeaza aici, sub blocare, pe partidele cu TVA la incasare (facturi, facturi de avans, note de debit), in afara
    -- alocarilor de storno: proportional, iar la alocarea care inchide factura, restul, ca suma sa dea exact TVA-ul facturii (P7), fara TVA-ul
    -- scazut de notele ei de credit (Codul fiscal art. 282 alin. (10), fin.ufn_OpenItemCreditedVat; R130). TVA-ul tratat la incasare e cel trecut pe
    -- 4428 (VatOnCollectionRon: fara partea nedeductibila a facturii de furnizor, R131), cu semnul lui (negativ cand avansul regularizat depaseste
    -- TVA-ul liniilor); baza e valoarea fara tot TVA-ul, cu semnul pastrat fata de sensul documentului (total minus TVA, in sensul rolului: pozitiva
    -- la factura obisnuita, negativa cand avansul regularizat depaseste liniile; R165), nu diferenta marimilor.
    -- Numai la partidele fara randuri pe cote (fin.OpenItemVat): celor cu cote le socoteste CollectionVatLedger partea exigibila, dupa alocare (R207).
    -- Cifre (SP-29): fin.OpenItem.Kind 1 = factura, 3 = factura de avans, 4 = nota de debit, 6 = sold initial (partidele al caror TVA la incasare
    -- devine exigibil aici); Role 1 = client, 2 = furnizor (partida furnizorului are sumele cu semn schimbat; rolul e si partea randului de TVA,
    -- Side: 1 colectat, 2 deductibil); fin.Allocation.Source 3 = compensare (singura intre parteneri sau roluri diferite), 4 = storno (nu face TVA
    -- exigibil); fin.Allocation.Status 1 = activa (2 = desfacuta); fin.FxDifference.Source 1 = alocare, 4 = indexare la plata.
    -- Corectiile F4 4.6 (alocare cu data intr-o luna deja reevaluata) se scriu in asteptare, pentru rularea urmatoare.
    -- Intoarce: 1) alocarile; 2) partidele inchise, cu ClosedAt al documentului (ultima inchidere a partidelor lui; NULL cat una mai are rest: nota de credit pe
    -- mai multe facturi are cate o partida pe factura, blocate toate inainte, in fin.usp_OpenItem_LockForAllocation; R160); 3) randurile de TVA la incasare; 4) diferentele de curs.
    -- Partidele unui partener unit se aloca si cu ale partenerului pastrat (N5.6): partenerul se compara pe cel efectiv (core.v_PartnerEffective).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Impartirile (proportii): deimpartitul e adus la decimal(15,2) x decimal(14,2), ca raportul sa ajunga la functia de rotunjire cu 10 zecimale,
    -- nu cu 6 (R112, G98); o valoare care nu incape in tipul ingust (TRY_CAST da NULL) se calculeaza ca inainte, fara eroarea 8115.

    DECLARE @Items TABLE (Id bigint PRIMARY KEY, CompanyId int, PartnerId int, EffectivePartnerId int, Role tinyint, Kind tinyint, CurrencyCode char(3), ExchangeRate decimal(19,6),
                          Amount decimal(19,2), AmountRon decimal(19,2), OpenAmount decimal(19,2), DocumentDate date, VatAmountRon decimal(19,2), VatOnCollectionRon decimal(19,2),
                          IsVatOnCollection bit);
    INSERT INTO @Items
    SELECT o.Id, o.CompanyId, o.PartnerId, COALESCE(e.EffectivePartnerId, o.PartnerId), o.Role, o.Kind, o.CurrencyCode, o.ExchangeRate, o.Amount, o.AmountRon,
        o.OpenAmount, o.DocumentDate, o.VatAmountRon, o.VatOnCollectionRon, o.IsVatOnCollection
    FROM (SELECT DebitOpenItemId AS Id FROM @Allocations UNION SELECT CreditOpenItemId FROM @Allocations) AS x
    JOIN fin.OpenItem AS o WITH (UPDLOCK, ROWLOCK, FORCESEEK (PK_OpenItem (Id))) ON o.Id = x.Id
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
    ORDER BY o.Id;

    IF EXISTS (SELECT 1 FROM @Allocations AS a WHERE a.DebitAmount <= 0 OR a.CreditAmount <= 0)
        THROW 51403, N'Suma alocată trebuie să fie pozitivă.', 1;
    IF EXISTS (SELECT 1 FROM @Allocations AS a
               LEFT JOIN @Items AS d ON d.Id = a.DebitOpenItemId
               LEFT JOIN @Items AS c ON c.Id = a.CreditOpenItemId
               WHERE d.Id IS NULL OR c.Id IS NULL OR d.CompanyId <> @CompanyId OR c.CompanyId <> @CompanyId)
        THROW 51021, N'Partida nu există în firma curentă.', 1;
    IF EXISTS (SELECT 1 FROM @Allocations AS a
               JOIN @Items AS d ON d.Id = a.DebitOpenItemId
               JOIN @Items AS c ON c.Id = a.CreditOpenItemId
               WHERE d.Amount < 0 OR c.Amount > 0)
        THROW 51401, N'Alocarea trebuie să lege o partidă de debit cu una de credit.', 1;
    IF EXISTS (SELECT 1 FROM @Allocations AS a
               JOIN @Items AS d ON d.Id = a.DebitOpenItemId
               JOIN @Items AS c ON c.Id = a.CreditOpenItemId
               WHERE a.Source <> 3 AND (d.EffectivePartnerId <> c.EffectivePartnerId OR d.Role <> c.Role))
        THROW 51402, N'Partidele aparțin altor parteneri sau roluri.', 1;
    IF EXISTS (SELECT 1 FROM @Allocations AS a
               JOIN @Items AS d ON d.Id = a.DebitOpenItemId
               JOIN @Items AS c ON c.Id = a.CreditOpenItemId
               WHERE (d.CurrencyCode <> c.CurrencyCode AND a.CrossRate IS NULL) OR (d.CurrencyCode = c.CurrencyCode AND a.DebitAmount <> a.CreditAmount AND a.IsIndexed = 0))
        THROW 51418, N'Partidele au monede diferite; alocarea cere un curs încrucișat.', 1;
    IF EXISTS (SELECT 1 FROM @Items AS i
               CROSS APPLY (SELECT SUM(a.DebitAmount) AS D FROM @Allocations AS a WHERE a.DebitOpenItemId = i.Id) AS dd
               CROSS APPLY (SELECT SUM(a.CreditAmount) AS C FROM @Allocations AS a WHERE a.CreditOpenItemId = i.Id) AS cc
               WHERE (i.Amount > 0 AND ISNULL(dd.D, 0) > i.OpenAmount) OR (i.Amount < 0 AND ISNULL(cc.C, 0) > -i.OpenAmount))
        THROW 51403, N'Suma alocată depășește restul de plată.', 1;

    DECLARE @Rows TABLE (RowNo int PRIMARY KEY, DebitOpenItemId bigint, CreditOpenItemId bigint, DebitAmount decimal(19,2), CreditAmount decimal(19,2),
                         AllocationDate date, Source tinyint, AmountRonDebit decimal(19,2), AmountRonCredit decimal(19,2), CompensationId int, WriteOffId int,
                         CommercialPaperId int, CrossRate decimal(19,6), CrossRateSource tinyint, DifferenceRon decimal(19,2), FxOpenItemId bigint,
                         IsIndexed bit, IndexedAmount decimal(19,2));
    INSERT INTO @Rows
    SELECT a.RowNo, a.DebitOpenItemId, a.CreditOpenItemId, a.DebitAmount, a.CreditAmount, a.AllocationDate, a.Source, a.AmountRonDebit, a.AmountRonCredit,
        a.CompensationId, a.WriteOffId, a.CommercialPaperId, a.CrossRate, a.CrossRateSource, a.DifferenceRon, a.FxOpenItemId, a.IsIndexed, a.IndexedAmount
    FROM @Allocations AS a;

    DECLARE @Inserted TABLE (AllocationId bigint, RowNo int);
    MERGE fin.Allocation AS t
    USING @Rows AS a ON 1 = 0
    WHEN NOT MATCHED THEN
        INSERT (CompanyId, DebitOpenItemId, CreditOpenItemId, DebitAmount, CreditAmount, AmountRonDebit, AmountRonCredit, AllocationDate, Source,
                CompensationId, WriteOffId, CommercialPaperId, CrossRate, CrossRateSource, Status, CreatedBy)
        VALUES (@CompanyId, a.DebitOpenItemId, a.CreditOpenItemId, a.DebitAmount, a.CreditAmount, a.AmountRonDebit, a.AmountRonCredit, a.AllocationDate,
                a.Source, a.CompensationId, a.WriteOffId, a.CommercialPaperId, a.CrossRate, a.CrossRateSource, 1, @UserId)
    OUTPUT inserted.Id, a.RowNo INTO @Inserted (AllocationId, RowNo);

    -- Restul de plata, valoarea lui contabila in lei (F4 4.1 pasul 6) si data inchiderii.
    UPDATE o
    SET OpenAmount    = o.OpenAmount - x.Delta,
        OpenAmountRon = CASE WHEN o.OpenAmount - x.Delta = 0 THEN 0 ELSE o.OpenAmountRon - x.DeltaRon END,
        IndexedOpenAmount = CASE WHEN o.IndexedAmount IS NULL THEN NULL ELSE (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(ISNULL(TRY_CAST(o.IndexedAmount AS decimal(15,2)) * TRY_CAST(o.OpenAmount - x.Delta AS decimal(14,2)) / o.Amount, o.IndexedAmount * (o.OpenAmount - x.Delta) / o.Amount), @AmountDecimals, @RoundingMode) AS rnd) END,
        ClosedAt      = CASE WHEN o.OpenAmount - x.Delta = 0 THEN x.LastDate END,
        ModifiedAt    = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fin.OpenItem AS o WITH (FORCESEEK (PK_OpenItem (Id)))
    JOIN (SELECT ItemId, SUM(Delta) AS Delta, SUM(DeltaRon) AS DeltaRon, MAX(AllocationDate) AS LastDate
          FROM (SELECT DebitOpenItemId AS ItemId, DebitAmount AS Delta, AmountRonDebit AS DeltaRon, AllocationDate FROM @Rows
                UNION ALL
                SELECT CreditOpenItemId, -CreditAmount, -AmountRonCredit, AllocationDate FROM @Rows) AS u
          GROUP BY ItemId) AS x ON x.ItemId = o.Id;

    INSERT INTO fin.FxRevaluationCorrection (CompanyId, OpenItemId, RunId, AllocationId, ForeignAmount, DifferenceRon, CreatedBy)
    SELECT @CompanyId, c.OpenItemId, c.RunId, ins.AllocationId, c.ForeignAmount, c.DifferenceRon, @UserId
    FROM @Corrections AS c JOIN @Inserted AS ins ON ins.RowNo = c.RowNo;

    -- Diferentele de curs realizate (F4 3.2): partida in valuta, suma ei, valoarea ei contabila si valoarea de decontare (cealalta parte).
    DECLARE @FxOut TABLE (Id bigint, AllocationId bigint);
    INSERT INTO fin.FxDifference (CompanyId, DifferenceDate, Source, AllocationId, PartnerId, Role, OpenItemId, CurrencyCode, ForeignAmount, CarryingAmountRon,
        SettlementAmountRon, DifferenceRon, IsIndexed, GlAccountCode, CreatedBy)
    OUTPUT inserted.Id, inserted.AllocationId INTO @FxOut (Id, AllocationId)
    SELECT @CompanyId, r.AllocationDate, CASE WHEN r.IsIndexed = 1 THEN 4 ELSE 1 END, ins.AllocationId, f.PartnerId, f.Role, r.FxOpenItemId,
        CASE WHEN r.IsIndexed = 1 THEN o.IndexCurrencyCode ELSE f.CurrencyCode END,
        CASE WHEN r.IsIndexed = 1 THEN r.IndexedAmount WHEN r.FxOpenItemId = r.DebitOpenItemId THEN r.DebitAmount ELSE r.CreditAmount END,
        CASE WHEN r.FxOpenItemId = r.DebitOpenItemId THEN r.AmountRonDebit ELSE r.AmountRonCredit END,
        CASE WHEN r.FxOpenItemId = r.DebitOpenItemId THEN r.AmountRonCredit ELSE r.AmountRonDebit END,
        r.DifferenceRon, r.IsIndexed,
        CASE WHEN r.IsIndexed = 1 THEN CASE WHEN r.DifferenceRon > 0 THEN N'768' ELSE N'668' END ELSE CASE WHEN r.DifferenceRon > 0 THEN N'765' ELSE N'665' END END,
        @UserId
    FROM @Rows AS r
    JOIN @Inserted AS ins ON ins.RowNo = r.RowNo
    JOIN @Items AS f ON f.Id = r.FxOpenItemId
    JOIN fin.OpenItem AS o ON o.Id = r.FxOpenItemId
    WHERE r.DifferenceRon <> 0;

    -- Ratele: restul de plata se repartizeaza pe scadente, in ordinea lor.
    DECLARE @Touched nvarchar(max) = (SELECT Id FROM @Items FOR JSON PATH);
    EXEC fin.usp_OpenItemSchedule_Refresh @Touched;

    -- TVA la incasare: partida cu TVA din fiecare alocare (debitul sau creditul), in ordinea randurilor din lot.
    DECLARE @Vat TABLE (RowNo int, ItemId bigint, Amount decimal(19,2), PRIMARY KEY (RowNo, ItemId));
    INSERT INTO @Vat (RowNo, ItemId, Amount)
    SELECT r.RowNo, v.ItemId, v.Amount
    FROM @Rows AS r
    CROSS APPLY (VALUES (r.DebitOpenItemId, r.DebitAmount), (r.CreditOpenItemId, r.CreditAmount)) AS v(ItemId, Amount)
    JOIN @Items AS i ON i.Id = v.ItemId
    WHERE r.Source <> 4 AND i.IsVatOnCollection = 1 AND i.Kind IN (1, 3, 4, 6) AND i.VatOnCollectionRon <> 0
      AND NOT EXISTS (SELECT 1 FROM fin.OpenItemVat AS q WHERE q.OpenItemId = i.Id);

    DECLARE @VatOut TABLE (OpenItemId bigint, AllocationId bigint, Side tinyint, ExigibilityDate date, BaseAmountRon decimal(19,2),
                           VatAmountRon decimal(19,2));
    WITH Calc AS (
        SELECT v.RowNo, v.ItemId, i.CompanyId, i.Role, r.AllocationDate, ins.AllocationId,
            ABS(i.OpenAmount) - SUM(v.Amount) OVER (PARTITION BY v.ItemId ORDER BY v.RowNo ROWS UNBOUNDED PRECEDING) AS OpenAfter,
            (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(ISNULL(TRY_CAST(v.Amount AS decimal(15,2)) * TRY_CAST(i.VatOnCollectionRon AS decimal(14,2)) / ABS(i.Amount), v.Amount * i.VatOnCollectionRon / ABS(i.Amount)), @AmountDecimals, @RoundingMode) AS rnd) AS PropVat,
            (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(ISNULL(TRY_CAST(v.Amount AS decimal(15,2)) * TRY_CAST((i.AmountRon - i.VatAmountRon) * CASE WHEN i.Role = 1 THEN 1 ELSE -1 END AS decimal(14,2)) / ABS(i.Amount), v.Amount * ((i.AmountRon - i.VatAmountRon) * CASE WHEN i.Role = 1 THEN 1 ELSE -1 END) / ABS(i.Amount)), @AmountDecimals, @RoundingMode) AS rnd) AS PropBase,
            i.VatOnCollectionRon - cr.VatRon AS TotalVat, (i.AmountRon - i.VatAmountRon) * CASE WHEN i.Role = 1 THEN 1 ELSE -1 END - cr.BaseRon AS TotalBase
        FROM @Vat AS v
        JOIN @Items AS i ON i.Id = v.ItemId
        CROSS APPLY fin.ufn_OpenItemCreditedVat(i.CompanyId, v.ItemId) AS cr
        JOIN @Rows AS r ON r.RowNo = v.RowNo
        JOIN @Inserted AS ins ON ins.RowNo = v.RowNo),
    WithPrevious AS (
        SELECT c.*,
            ISNULL(SUM(c.PropVat) OVER (PARTITION BY c.ItemId ORDER BY c.RowNo ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS BatchVat,
            ISNULL(SUM(c.PropBase) OVER (PARTITION BY c.ItemId ORDER BY c.RowNo ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS BatchBase
        FROM Calc AS c)
    INSERT INTO fin.VatCashEntry (CompanyId, OpenItemId, AllocationId, Side, ExigibilityDate, BaseAmountRon, VatAmountRon, IsReversal, CreatedBy)
    OUTPUT inserted.OpenItemId, inserted.AllocationId, inserted.Side, inserted.ExigibilityDate, inserted.BaseAmountRon, inserted.VatAmountRon
        INTO @VatOut
    SELECT w.CompanyId, w.ItemId, w.AllocationId, w.Role, w.AllocationDate,
        CASE WHEN w.OpenAfter = 0 THEN w.TotalBase - prior.Base - w.BatchBase ELSE w.PropBase END,
        CASE WHEN w.OpenAfter = 0 THEN w.TotalVat - prior.Vat - w.BatchVat ELSE w.PropVat END,
        0, @UserId
    FROM WithPrevious AS w
    CROSS APPLY (SELECT ISNULL(SUM(e.VatAmountRon), 0) AS Vat, ISNULL(SUM(e.BaseAmountRon), 0) AS Base
                 FROM fin.VatCashEntry AS e WHERE e.OpenItemId = w.ItemId) AS prior;

    SELECT ins.AllocationId, r.RowNo, d.PartnerId, d.Role, r.DebitOpenItemId, d.SourceDocumentType AS DebitSourceDocumentType,
        d.SourceDocumentId AS DebitSourceDocumentId, d.CurrencyCode AS DebitCurrencyCode, d.ExchangeRate AS DebitExchangeRate, r.CreditOpenItemId,
        c.SourceDocumentType AS CreditSourceDocumentType, c.SourceDocumentId AS CreditSourceDocumentId, c.CurrencyCode AS CreditCurrencyCode,
        c.ExchangeRate AS CreditExchangeRate, r.DebitAmount AS Amount, r.AmountRonDebit, r.AmountRonCredit, r.AllocationDate, r.Source, r.CreditAmount
    FROM @Inserted AS ins
    JOIN @Rows AS r ON r.RowNo = ins.RowNo
    JOIN fin.OpenItem AS d ON d.Id = r.DebitOpenItemId
    JOIN fin.OpenItem AS c ON c.Id = r.CreditOpenItemId
    ORDER BY r.RowNo;

    SELECT o.Id, o.PartnerId, o.Role, o.Kind, o.SourceDocumentType, o.SourceDocumentId, CASE WHEN d.OpenItems = 0 THEN d.ClosedAt END AS ClosedAt
    FROM fin.OpenItem AS o JOIN @Items AS i ON i.Id = o.Id
    CROSS APPLY (SELECT COUNT(CASE WHEN x.OpenAmount <> 0 THEN 1 END) AS OpenItems, MAX(x.ClosedAt) AS ClosedAt
                 FROM fin.OpenItem AS x
                 WHERE x.SourceDocumentType = o.SourceDocumentType AND x.SourceDocumentId = o.SourceDocumentId AND x.Role = o.Role AND x.CompanyId = @CompanyId) AS d
    WHERE o.OpenAmount = 0 AND i.OpenAmount <> 0;

    SELECT v.OpenItemId, o.SourceDocumentType, o.SourceDocumentId, v.Side, v.ExigibilityDate, v.BaseAmountRon, v.VatAmountRon, CAST(0 AS bit) AS IsReversal,
        o.PartnerId
    FROM @VatOut AS v JOIN fin.OpenItem AS o ON o.Id = v.OpenItemId;

    SELECT x.Id, x.DifferenceDate, x.Source, x.AllocationId, x.PartnerId, x.Role, x.OpenItemId, x.CurrencyCode, x.ForeignAmount, x.DifferenceRon, x.IsIndexed,
        x.GlAccountCode, x.IsReversal
    FROM fin.FxDifference AS x JOIN @FxOut AS f ON f.Id = x.Id;
END;
