CREATE OR ALTER PROCEDURE fa.usp_AssetRestructure_Validate
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8),
    @Number      nvarchar(30),
    @Moves       fa.AssetRestructureMoveList READONLY
AS
BEGIN
    -- Validarea compunerii sau descompunerii (02.15 M4 3.4, 2 regula 5), in tranzactia aplicatiei (SP-03). @Moves: sumele mutate pe regim, calculate in
    -- C# din soldurile citite cu fa.usp_AssetRestructure_Inputs. Totalurile pe regim se pastreaza la ban (65473 compunere, 65482 descompunere); un sold
    -- schimbat intre timp da 65403. Fisele noi primesc numarul de inventar, regimurile (durata = cea ramasa, din luna efectului) si locul; jurnalul
    -- primeste MERGE_OUT/MERGE_IN sau SPLIT_OUT/SPLIT_IN la luna efectului. Sursele inchise trec in starea 7. Fara nota (aceeasi grupa).
    -- Intoarce fisele implicate (cu rolul), apoi RowVersion.
    -- Cifrele (SP-29): documentul (Status) 1 ciorna, 3 validat; fisa (Asset.Status) 1 asteapta punerea in functiune, 2 in functiune, 3 conservata, 4 amortizata complet,
    -- 7 compusa in alta fisa; fisa noua are starea 0 numai pana primeste numarul, in aceeasi procedura; rotunjirea implicita (RoundingMode) 1 jumatatea se departeaza de zero.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Partea din restul de reluat (rest x brut mutat / brut): operanzii sunt adusi la decimal(13,2) x decimal(16,4) / decimal(19,4), ca raportul sa
    -- ajunga la functia de rotunjire cu 10 zecimale, nu cu 6 (R112, G98); o valoare care nu incape in tipul ingust (TRY_CAST da NULL) se calculeaza ca
    -- inainte, fara eroarea 8115.

    DECLARE @Status tinyint, @Current binary(8), @Kind varchar(5), @Date date, @Month date, @TargetAssetId bigint;
    SELECT @Status = Status, @Current = RowVersion, @Kind = RestructureKind, @Date = DocumentDate, @Month = EffectiveMonth, @TargetAssetId = TargetAssetId
    FROM fa.AssetRestructure WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Documentul de compunere sau descompunere nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65405, N'Documentul nu mai este ciornă; a fost deja validat, stornat sau anulat.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Documentul a fost modificat între timp de alt utilizator; reîncărcați-l.', 1;

    DECLARE @Assets fa.AssetIdList;
    INSERT INTO @Assets (Id) SELECT AssetId FROM fa.AssetRestructureSource WHERE AssetRestructureId = @Id;

    IF EXISTS (SELECT 1 FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK) JOIN @Assets AS s ON s.Id = a.Id WHERE a.Status NOT IN (1, 2, 4))
        OR (EXISTS (SELECT 1 FROM @Assets AS s JOIN fa.Asset AS a ON a.Id = s.Id WHERE a.Status = 1)
            AND (@Kind <> 'MERGE' OR EXISTS (SELECT 1 FROM @Assets AS s JOIN fa.Asset AS a ON a.Id = s.Id WHERE a.Status IN (2, 4))))
        OR EXISTS (SELECT 1 FROM @Assets AS s JOIN fa.Asset AS c ON c.ParentAssetId = s.Id WHERE c.Status IN (1, 2, 3, 4))
        THROW 65472, N'Sursele sunt fișe în funcțiune sau amortizate complet sau, numai la compunere, toate în curs de punere în funcțiune; fără componente active (nu în conservare, ieșite sau compuse).', 1;

    -- Compunerea fiselor nepuse in functiune (raspunsul 10): tinta ramane in starea 1, fara data PIF si fara inceputul amortizarii; PIF-ul se face pe
    -- ea (sursa PIF-ului „FixedAssets.AssetRestructure”, linia = tinta).
    DECLARE @Pending bit = CASE WHEN EXISTS (SELECT 1 FROM @Assets AS s JOIN fa.Asset AS a ON a.Id = s.Id WHERE a.Status = 1) THEN 1 ELSE 0 END;

    -- Fisa tinta existenta (raspunsul 10): aceeasi grupa si aceeasi stare ca sursele; luna efectului neamortizata si pe ea (65402).
    DECLARE @Checked fa.AssetIdList;
    INSERT INTO @Checked (Id) SELECT Id FROM @Assets;
    IF @TargetAssetId IS NOT NULL
    BEGIN
        DECLARE @TargetStatus tinyint, @TargetGroup int;
        SELECT @TargetStatus = Status, @TargetGroup = AssetGroupId FROM fa.Asset WITH (UPDLOCK, HOLDLOCK) WHERE Id = @TargetAssetId AND CompanyId = @CompanyId;
        IF @TargetStatus IS NULL OR @TargetStatus NOT IN (1, 2, 4)
            OR EXISTS (SELECT 1 FROM @Assets AS s JOIN fa.Asset AS a ON a.Id = s.Id
                       WHERE a.AssetGroupId <> @TargetGroup OR (a.Status = 1 AND @TargetStatus <> 1) OR (a.Status <> 1 AND @TargetStatus = 1))
            THROW 65406, N'Fișa țintă existentă nu mai este în grupa și în starea surselor; reîncărcați documentul.', 1;
        INSERT INTO @Checked (Id) VALUES (@TargetAssetId);
    END;

    EXEC fa.usp_AssetOperation_Check @Assets = @Checked, @EffectiveDate = @Month;

    -- Pe TAX, sursele cu amortizare inceputa au aceeasi metoda (65471).
    IF @Kind = 'MERGE' AND (
        SELECT COUNT(DISTINCT p.Method)
        FROM @Assets AS s
        JOIN fa.AssetBook AS b ON b.AssetId = s.Id AND b.BookCode = 'TAX'
        JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId
        JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = s.Id AND v.BookCode = 'TAX'
        WHERE v.AccumulatedDepreciation <> 0 OR v.DepreciatedMonths <> 0 OR b.PriorDepreciationMonths <> 0) > 1
        THROW 65471, N'Sursele au metode fiscale diferite și amortizarea începută; nu se pot compune.', 1;

    -- Soldurile surselor la validare.
    DECLARE @Balances TABLE (AssetId bigint NOT NULL, BookCode varchar(4) NOT NULL, Gross decimal(19,4) NOT NULL, Depreciation decimal(19,4) NOT NULL,
        Impairment decimal(19,4) NOT NULL, Reserve decimal(19,4) NOT NULL, PRIMARY KEY (AssetId, BookCode));
    INSERT INTO @Balances (AssetId, BookCode, Gross, Depreciation, Impairment, Reserve)
    SELECT b.AssetId, b.BookCode, ISNULL(v.GrossValue, 0), ISNULL(v.AccumulatedDepreciation, 0), ISNULL(v.Impairment, 0), ISNULL(v.RevaluationReserve, 0)
    FROM @Assets AS s
    JOIN fa.AssetBook AS b ON b.AssetId = s.Id
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = b.AssetId AND v.BookCode = b.BookCode;

    IF EXISTS (SELECT 1 FROM @Moves AS m
               WHERE NOT EXISTS (SELECT 1 FROM @Balances AS x WHERE x.AssetId = m.SourceAssetId AND x.BookCode = m.BookCode)
                  OR NOT EXISTS (SELECT 1 FROM fa.AssetRestructureTarget AS t WHERE t.AssetRestructureId = @Id AND t.LineNumber = m.TargetLineNumber))
        THROW 65406, N'Sumele mutate nu corespund surselor și fișelor rezultate ale documentului.', 1;

    -- Totalurile pe fiecare sursa si regim: toate sumele mutate (inclusiv partea pastrata de sursa) fac exact soldul.
    IF EXISTS (
        SELECT 1
        FROM @Balances AS x
        OUTER APPLY (SELECT SUM(m.GrossDelta) AS Gross, SUM(m.DepreciationDelta) AS Depreciation, SUM(m.ImpairmentDelta) AS Impairment,
                            SUM(m.ReserveDelta) AS Reserve
                     FROM @Moves AS m WHERE m.SourceAssetId = x.AssetId AND m.BookCode = x.BookCode) AS m
        WHERE ISNULL(m.Gross, 0) <> x.Gross OR ISNULL(m.Depreciation, 0) <> x.Depreciation OR ISNULL(m.Impairment, 0) <> x.Impairment
           OR ISNULL(m.Reserve, 0) <> x.Reserve)
    BEGIN
        IF @Kind = 'MERGE'
            THROW 65473, N'Totalurile după compunere nu se potrivesc cu soldurile surselor (verificare de siguranță); reîncărcați documentul.', 1;
        THROW 65482, N'Totalurile după descompunere nu se potrivesc cu soldurile sursei (verificare de siguranță); reîncărcați documentul.', 1;
    END;

    -- Fisele noi (tintele care nu sunt chiar sursa).
    DECLARE @Created TABLE (TargetId bigint NOT NULL PRIMARY KEY, LineNumber smallint NOT NULL, AssetId bigint NOT NULL, NewStatus tinyint NOT NULL);
    MERGE INTO fa.Asset AS target
    USING (
        SELECT t.Id AS TargetId, t.LineNumber, f.CompanyId, COALESCE(t.Name, f.Name) AS Name, f.AssetGroupId, f.ClassificationId, f.AcquisitionModeId,
               f.IsLeased, CASE WHEN @Pending = 1 THEN 1 WHEN @Kind = 'MERGE' AND NOT EXISTS (SELECT 1 FROM @Assets AS s JOIN fa.Asset AS a ON a.Id = s.Id WHERE a.Status = 2)
                                THEN 4 ELSE CASE WHEN @Kind = 'MERGE' THEN 2 ELSE f.Status END END AS NewStatus
        FROM fa.AssetRestructureTarget AS t
        CROSS APPLY (SELECT TOP (1) a.CompanyId, a.Name, a.AssetGroupId, a.ClassificationId, a.AcquisitionModeId, a.IsLeased, a.Status
                     FROM fa.AssetRestructureSource AS s JOIN fa.Asset AS a ON a.Id = s.AssetId
                     WHERE s.AssetRestructureId = @Id ORDER BY s.LineNumber) AS f
        WHERE t.AssetRestructureId = @Id AND t.KeepsSource = 0 AND t.AssetId IS NULL
    ) AS s ON 1 = 0
    WHEN NOT MATCHED THEN
        INSERT (CompanyId, Name, AssetGroupId, ClassificationId, AcquisitionModeId, Status, IntakeDate, CommissioningDate, IsLeased, CreatedBy)
        VALUES (s.CompanyId, s.Name, s.AssetGroupId, s.ClassificationId, s.AcquisitionModeId, 0, @Date, CASE WHEN @Pending = 1 THEN NULL ELSE @Date END,
                s.IsLeased, @UserId)
    OUTPUT s.TargetId, s.LineNumber, inserted.Id, s.NewStatus INTO @Created (TargetId, LineNumber, AssetId, NewStatus);

    UPDATE t SET AssetId = c.AssetId
    FROM fa.AssetRestructureTarget AS t
    JOIN @Created AS c ON c.TargetId = t.Id;

    -- Fisele care primesc valori: cele noi si tinta existenta.
    DECLARE @Into TABLE (TargetId bigint NOT NULL PRIMARY KEY, LineNumber smallint NOT NULL, AssetId bigint NOT NULL);
    INSERT INTO @Into (TargetId, LineNumber, AssetId) SELECT TargetId, LineNumber, AssetId FROM @Created;
    INSERT INTO @Into (TargetId, LineNumber, AssetId)
    SELECT t.Id, t.LineNumber, t.AssetId FROM fa.AssetRestructureTarget AS t
    WHERE t.AssetRestructureId = @Id AND t.KeepsSource = 0 AND t.AssetId = @TargetAssetId;

    DECLARE @NewAssets core.BigIdList;
    INSERT INTO @NewAssets (Id) SELECT AssetId FROM @Created;
    DECLARE @Numbers TABLE (AssetId bigint NOT NULL PRIMARY KEY, InventoryNumber nvarchar(30) NOT NULL);
    INSERT INTO @Numbers (AssetId, InventoryNumber)
    EXEC fa.usp_Asset_AssignInventoryNumbers @CompanyId = @CompanyId, @UserId = @UserId, @AssetIds = @NewAssets;

    -- Fisele noi se creeaza in starea 0 (fara numar) si trec in starea finala dupa numerotare (CK_Asset_Number).
    UPDATE a SET Status = c.NewStatus, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a JOIN @Created AS c ON c.AssetId = a.Id;

    -- Regimurile fiselor noi: profilul sursei (la compunere, pe TAX profilul surselor cu amortizare inceputa, altfel al grupei; pe BOOK si IFRS al
    -- grupei), durata = durata ramasa (a tintei sau, implicit, cea mai lunga a surselor), amortizarea din luna efectului.
    DECLARE @SourceBooks TABLE (AssetId bigint NOT NULL, BookCode varchar(4) NOT NULL, ProfileId int NOT NULL, Remaining smallint NOT NULL,
        Started bit NOT NULL, UnitsTotal decimal(19,4) NULL, PRIMARY KEY (AssetId, BookCode));
    INSERT INTO @SourceBooks (AssetId, BookCode, ProfileId, Remaining, Started, UnitsTotal)
    SELECT b.AssetId, b.BookCode, b.DepreciationProfileId,
           CAST(CASE WHEN b.UsefulLifeMonths - b.PriorDepreciationMonths - ISNULL(v.DepreciatedMonths, 0) < 1 THEN 1
                     ELSE b.UsefulLifeMonths - b.PriorDepreciationMonths - ISNULL(v.DepreciatedMonths, 0) END AS smallint),
           CASE WHEN ISNULL(v.AccumulatedDepreciation, 0) <> 0 OR ISNULL(v.DepreciatedMonths, 0) <> 0 OR b.PriorDepreciationMonths <> 0 THEN 1 ELSE 0 END,
           b.UnitsTotal
    FROM @Assets AS s
    JOIN fa.AssetBook AS b ON b.AssetId = s.Id
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = b.AssetId AND v.BookCode = b.BookCode;

    INSERT INTO fa.AssetBook (AssetId, BookCode, DepreciationProfileId, UsefulLifeMonths, DepreciationStart, SalvageValue, UnitsTotal, CreatedBy)
    SELECT c.AssetId, k.BookCode,
           CASE WHEN @Kind = 'SPLIT' THEN k.ProfileId
                WHEN k.BookCode = 'TAX' THEN COALESCE((SELECT TOP (1) x.ProfileId FROM @SourceBooks AS x WHERE x.BookCode = 'TAX' AND x.Started = 1
                                                       ORDER BY x.AssetId), gb.DepreciationProfileId, k.ProfileId)
                ELSE COALESCE(gb.DepreciationProfileId, k.ProfileId) END,
           CASE WHEN k.BookCode <> 'TAX' AND t.RemainingLifeMonths IS NOT NULL THEN t.RemainingLifeMonths ELSE k.Remaining END,
           CASE WHEN @Pending = 1 THEN NULL ELSE @Month END, 0, CASE WHEN @Kind = 'SPLIT' THEN k.UnitsTotal END, @UserId
    FROM @Created AS c
    JOIN fa.AssetRestructureTarget AS t ON t.Id = c.TargetId
    JOIN fa.Asset AS a ON a.Id = c.AssetId
    CROSS APPLY (SELECT x.BookCode, MAX(x.Remaining) AS Remaining, MIN(x.ProfileId) AS ProfileId, MAX(x.UnitsTotal) AS UnitsTotal
                 FROM @SourceBooks AS x GROUP BY x.BookCode) AS k
    LEFT JOIN fa.AssetGroupBook AS gb ON gb.AssetGroupId = a.AssetGroupId AND gb.BookCode = k.BookCode;

    -- Pe TAX durata ramasa a fisei noi e cel mult maximul clasei ei din catalog (65440, ca la estimari).
    DECLARE @TaxLife nvarchar(30) = (
        SELECT TOP (1) a.InventoryNumber
        FROM @Created AS c
        JOIN fa.Asset AS a ON a.Id = c.AssetId
        JOIN fa.AssetBook AS b ON b.AssetId = a.Id AND b.BookCode = 'TAX'
        JOIN fa.AssetClassification AS k ON k.Id = a.ClassificationId
        WHERE k.MaxLifeYears IS NOT NULL AND b.UsefulLifeMonths > FLOOR(k.MaxLifeYears * 12)
        ORDER BY a.InventoryNumber);
    -- Tinta existenta: durata ramasa ramane sau, cu RemainingLifeMonths pe linia tintei, se prelungeste pe fiecare regim (durata = lunile consumate +
    -- durata ramasa noua; la tinta in curs, chiar durata noua). Durata dinainte se tine pentru stornare. Tinta amortizata complet cere durata (65406).
    IF @TargetAssetId IS NOT NULL
    BEGIN
        DECLARE @NewLife smallint = (SELECT RemainingLifeMonths FROM fa.AssetRestructureTarget WHERE AssetRestructureId = @Id AND AssetId = @TargetAssetId);
        IF @NewLife IS NULL AND @TargetStatus = 4
            THROW 65406, N'Fișa țintă este amortizată complet: alegeți durata prelungită pe care se amortizează valoarea adăugată.', 1;
        IF @NewLife IS NOT NULL
        BEGIN
            INSERT INTO fa.AssetRestructureTargetBook (AssetRestructureId, AssetId, BookCode, PriorUsefulLifeMonths, NewUsefulLifeMonths)
            SELECT @Id, b.AssetId, b.BookCode, b.UsefulLifeMonths,
                   CAST(CASE WHEN @TargetStatus = 1 THEN @NewLife
                             ELSE b.PriorDepreciationMonths + ISNULL(v.DepreciatedMonths, 0) + @NewLife END AS smallint)
            FROM fa.AssetBook AS b
            LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = b.AssetId AND v.BookCode = b.BookCode
            WHERE b.AssetId = @TargetAssetId;

            UPDATE b SET UsefulLifeMonths = x.NewUsefulLifeMonths, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            FROM fa.AssetBook AS b
            JOIN fa.AssetRestructureTargetBook AS x ON x.AssetRestructureId = @Id AND x.AssetId = b.AssetId AND x.BookCode = b.BookCode;

            -- Pe TAX durata ramasa noua e cel mult maximul clasei din catalog (65440).
            IF EXISTS (SELECT 1 FROM fa.Asset AS a JOIN fa.AssetClassification AS k ON k.Id = a.ClassificationId
                       WHERE a.Id = @TargetAssetId AND k.MaxLifeYears IS NOT NULL AND @NewLife > FLOOR(k.MaxLifeYears * 12))
                SET @TaxLife = (SELECT InventoryNumber FROM fa.Asset WHERE Id = @TargetAssetId);
        END;
    END;

    IF @TaxLife IS NOT NULL
    BEGIN
        DECLARE @TaxLifeMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Durata fiscală rămasă a fișei noi ', @TaxLife,
            N' depășește durata maximă a clasei din catalog (HG 2139/2004); alegeți altă clasă sau o durată mai scurtă.'));
        THROW 65440, @TaxLifeMessage, 1;
    END;

    -- Restul de reluat al donatiei sau plusului (4753/4754, M7.8) trece pe fisele noi proportional cu valoarea bruta BOOK mutata; ultima tinta ia
    -- diferenta de rotunjire cand sursa nu pastreaza nimic. Se scrie inaintea jurnalului, cat soldurile surselor sunt cele dinainte.
    WITH m AS (
        SELECT x.SourceAssetId, c.AssetId, SUM(x.GrossDelta) AS Gross
        FROM @Moves AS x
        JOIN @Into AS c ON c.LineNumber = x.TargetLineNumber
        WHERE x.BookCode = 'BOOK'
        GROUP BY x.SourceAssetId, c.AssetId
        HAVING SUM(x.GrossDelta) > 0
    ), s AS (
        SELECT m.SourceAssetId, m.AssetId, g.Operation, g.Remaining,
               CAST((SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(ISNULL(TRY_CAST(g.Remaining AS decimal(13,2)) * TRY_CAST(m.Gross AS decimal(16,4)) / TRY_CAST(v.GrossValue AS decimal(19,4)), g.Remaining * m.Gross / v.GrossValue), @AmountDecimals, @RoundingMode) AS rnd) AS decimal(19,2)) AS Share,
               ROW_NUMBER() OVER (PARTITION BY m.SourceAssetId ORDER BY m.AssetId DESC) AS FromLast,
               CASE WHEN SUM(m.Gross) OVER (PARTITION BY m.SourceAssetId) >= v.GrossValue THEN 1 ELSE 0 END AS MovesAll
        FROM m
        JOIN fa.tvf_AssetGrant(@CompanyId) AS g ON g.AssetId = m.SourceAssetId AND g.Remaining > 0
        JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = m.SourceAssetId AND v.BookCode = 'BOOK' AND v.GrossValue > 0
    ), t AS (
        SELECT s.*, SUM(s.Share) OVER (PARTITION BY s.SourceAssetId) - s.Share AS Others
        FROM s
    )
    INSERT INTO fa.AssetGrantTransfer (AssetRestructureId, FromAssetId, ToAssetId, Operation, Amount, CreatedBy)
    SELECT @Id, t.SourceAssetId, t.AssetId, t.Operation, a.Amount, @UserId
    FROM t
    CROSS APPLY (SELECT CASE WHEN t.MovesAll = 1 AND t.FromLast = 1 THEN t.Remaining - t.Others ELSE t.Share END AS Amount) AS a
    WHERE a.Amount > 0;

    -- Locul fiselor noi: cel ales pe tinta sau locul curent al (primei) surse.
    INSERT INTO fa.AssetPlacement (AssetId, ValidFrom, LocationId, ResponsibleEmployeeId, CostCenterId, DepartmentId, SourceDocumentType, SourceDocumentId,
        CreatedBy, CustodyId)
    SELECT c.AssetId, @Date, COALESCE(t.LocationId, p.LocationId), COALESCE(t.ResponsibleEmployeeId, p.ResponsibleEmployeeId),
           COALESCE(t.CostCenterId, p.CostCenterId), p.DepartmentId, 'FixedAssets.AssetRestructure', @Id, @UserId,
           CASE WHEN t.LocationId IS NULL THEN p.CustodyId END
    FROM @Created AS c
    JOIN fa.AssetRestructureTarget AS t ON t.Id = c.TargetId
    OUTER APPLY (SELECT TOP (1) x.LocationId, x.ResponsibleEmployeeId, x.CostCenterId, x.DepartmentId, x.CustodyId
                 FROM fa.AssetRestructureSource AS s JOIN fa.AssetPlacement AS x ON x.AssetId = s.AssetId AND x.ValidTo IS NULL
                 WHERE s.AssetRestructureId = @Id ORDER BY s.LineNumber) AS p;

    -- Jurnalul: iesirea de pe sursa (tot ce nu ramane pe ea) si intrarea pe fisele noi, la luna efectului.
    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DepreciationDelta, ImpairmentDelta, ReserveDelta, DocumentType,
        DocumentId, DocumentLineId, CreatedBy)
    SELECT m.SourceAssetId, m.BookCode, @Month, CASE @Kind WHEN 'MERGE' THEN 'MERGE_OUT' ELSE 'SPLIT_OUT' END, -SUM(m.GrossDelta), -SUM(m.DepreciationDelta),
           -SUM(m.ImpairmentDelta), -SUM(m.ReserveDelta), 'FixedAssets.AssetRestructure', @Id, NULL, @UserId
    FROM @Moves AS m
    JOIN fa.AssetRestructureTarget AS t ON t.AssetRestructureId = @Id AND t.LineNumber = m.TargetLineNumber AND t.KeepsSource = 0
    GROUP BY m.SourceAssetId, m.BookCode
    HAVING SUM(m.GrossDelta) <> 0 OR SUM(m.DepreciationDelta) <> 0 OR SUM(m.ImpairmentDelta) <> 0 OR SUM(m.ReserveDelta) <> 0;

    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DepreciationDelta, ImpairmentDelta, ReserveDelta, DocumentType,
        DocumentId, DocumentLineId, CreatedBy)
    SELECT c.AssetId, m.BookCode, @Month, CASE @Kind WHEN 'MERGE' THEN 'MERGE_IN' ELSE 'SPLIT_IN' END, SUM(m.GrossDelta), SUM(m.DepreciationDelta),
           SUM(m.ImpairmentDelta), SUM(m.ReserveDelta), 'FixedAssets.AssetRestructure', @Id, c.TargetId, @UserId
    FROM @Moves AS m
    JOIN @Into AS c ON c.LineNumber = m.TargetLineNumber
    GROUP BY c.AssetId, c.TargetId, m.BookCode
    HAVING SUM(m.GrossDelta) <> 0 OR SUM(m.DepreciationDelta) <> 0 OR SUM(m.ImpairmentDelta) <> 0 OR SUM(m.ReserveDelta) <> 0;

    -- Starea surselor: compusa (7) cand nu pastreaza nimic.
    UPDATE s SET PriorAssetStatus = a.Status
    FROM fa.AssetRestructureSource AS s
    JOIN fa.Asset AS a ON a.Id = s.AssetId
    WHERE s.AssetRestructureId = @Id;

    UPDATE a SET Status = 7, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN @Assets AS s ON s.Id = a.Id
    WHERE NOT EXISTS (SELECT 1 FROM fa.AssetRestructureTarget AS t WHERE t.AssetRestructureId = @Id AND t.KeepsSource = 1);

    UPDATE fa.AssetRestructure
    SET Number = @Number, Status = 3, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    EXEC fa.usp_AssetRestructure_Effects @CompanyId = @CompanyId, @Id = @Id;

    SELECT RowVersion FROM fa.AssetRestructure WHERE Id = @Id;
END;
