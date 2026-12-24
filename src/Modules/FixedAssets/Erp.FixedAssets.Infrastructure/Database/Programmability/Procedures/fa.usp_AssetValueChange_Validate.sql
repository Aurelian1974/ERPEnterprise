CREATE OR ALTER PROCEDURE fa.usp_AssetValueChange_Validate
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8),
    @Number      nvarchar(30),
    @Deltas      fa.AssetValueChangeBookDeltaList READONLY
AS
BEGIN
    -- Validarea documentului de modificare a valorii (02.15 M4 3.2), in tranzactia aplicatiei (SP-03); planul nou il scrie aplicatia dupa (decizia 3 a
    -- detalierii M4), iar nota pleaca prin MijlocFixModificat. Pasul M4.2 valideaza modernizarea (IMPROVEMENT), M4.3 deprecierea si reluarea ei
    -- (blocul de mai jos), M4.4 reevaluarea (@Deltas, calculate in aplicatie); celelalte feluri vin cu pasii lor.
    -- Modernizarea:
    --   * regulile comune (fa.usp_AssetOperation_Check, 65402) si starea fiselor (65401);
    --   * fisa amortizata complet (starea 4 sau un regim fara valoare de amortizat) cere durata ramasa noua (65412) si revine in functiune (starea 2);
    --   * durata ramasa noua (luni de la luna efectului) devine durata totala: lunile deja amortizate + lunile pana la luna efectului + durata ramasa;
    --     pe TAX durata ramasa e cel mult maximul clasei (65440); estimarile vechi raman in fa.AssetValueChangeBook pentru stornare;
    --   * fara componenta: IMPROVEMENT pe fiecare regim al fisei, in luna efectului;
    --   * cu componenta (OMFP 1802, abordarea pe componente): fisa noua MF <parinte>/n in functiune de la data documentului, cu regimurile BOOK si IFRS ale
    --     parintelui (durata = durata ramasa a liniei, inceputul = luna efectului) si TAX fara amortizare (profilul NONE), cu locul curent al parintelui;
    --     valoarea intra pe BOOK si IFRS ale componentei si pe TAX al parintelui (legea fiscala nu are componente).
    -- Intoarce liniile pentru nota (fisa contata pe BOOK, grupa, centrul de cost, suma, sursa), apoi RowVersion.
    -- Cifrele (SP-29): documentul (Status) 1 ciorna, 3 validat; fisa (Asset.Status) 2 in functiune, 3 conservata, 4 amortizata complet; profilul (Method) 1 liniara,
    -- 4 unitati produse, 5 fara amortizare; reclasificarea (ReclassCause) 1 schimbarea grupei, 2 corectarea incadrarii; componenta noua are starea 0 numai pana
    -- primeste numarul, in aceeasi procedura; rotunjirea implicita (RoundingMode) 1 jumatatea se departeaza de zero.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);

    DECLARE @Status tinyint, @Current binary(8), @Kind varchar(20), @Date date, @Month date;
    SELECT @Status = Status, @Current = RowVersion, @Kind = ChangeKind, @Date = DocumentDate, @Month = EffectiveMonth
    FROM fa.AssetValueChange WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Documentul nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65405, N'Documentul nu mai este ciornă; a fost deja validat, stornat sau anulat.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Documentul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;
    IF NOT EXISTS (SELECT 1 FROM fa.AssetValueChangeLine WHERE AssetValueChangeId = @Id)
        THROW 65406, N'Documentul are cel puțin o fișă.', 1;

    DECLARE @Assets fa.AssetIdList;
    INSERT INTO @Assets (Id) SELECT DISTINCT AssetId FROM fa.AssetValueChangeLine WHERE AssetValueChangeId = @Id;
    IF EXISTS (SELECT 1 FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK) JOIN @Assets AS s ON s.Id = a.Id
               WHERE a.Status NOT IN (2, 3, 4) OR (@Kind = 'IMPAIRMENT' AND a.Status = 4))
        THROW 65401, N'Fișa nu mai este în starea cerută de operație (în funcțiune, în conservare sau, la modernizare, amortizată complet).', 1;

    EXEC fa.usp_AssetOperation_Check @Assets = @Assets, @EffectiveDate = @Month;

    -- Reevaluarea (M4.4, 02.15 M4 3.2). Efectul pe regim il calculeaza aplicatia (fa.usp_AssetValueChange_RevaluationInputs, apoi calculatorul C#
    -- cu rotunjirea firmei): metoda neta (amortizarea eliminata) sau bruta (proportional), deprecierea inchisa, diferenta pe rezerva (105), pe venit
    -- (7813, pana la cheltuiala anterioara) sau pe cheltuiala (6813, dupa rezerva). Aici: fiecare linie are efectul BOOK, iar valoarea neta dupa efect e
    -- valoarea justa (altfel soldurile s-au schimbat intre timp, 65403); fisa amortizata complet cere durata ramasa noua (65412) si revine in functiune.
    -- Cota lunara a planului dinaintea primei reevaluari a regimului (HistoricalDepreciation) ramane pentru transferul surplusului din AML.
    IF @Kind = 'REVALUATION'
    BEGIN
        IF EXISTS (SELECT 1 FROM fa.AssetValueChangeLine AS l
                   WHERE l.AssetValueChangeId = @Id AND NOT EXISTS (SELECT 1 FROM @Deltas AS x WHERE x.LineId = l.Id AND x.BookCode = 'BOOK'))
           OR EXISTS (SELECT 1 FROM @Deltas AS x WHERE NOT EXISTS (SELECT 1 FROM fa.AssetValueChangeLine AS l WHERE l.Id = x.LineId AND l.AssetValueChangeId = @Id))
            THROW 65406, N'Efectul reevaluării lipsește pentru o fișă a documentului.', 1;

        DECLARE @Stale nvarchar(30) = (
            SELECT TOP (1) a.InventoryNumber
            FROM @Deltas AS x
            JOIN fa.AssetValueChangeLine AS l ON l.Id = x.LineId
            JOIN fa.Asset AS a ON a.Id = l.AssetId
            LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = l.AssetId AND v.BookCode = x.BookCode
            WHERE ISNULL(v.GrossValue, 0) - ISNULL(v.AccumulatedDepreciation, 0) - ISNULL(v.Impairment, 0)
                  + x.GrossDelta - x.DepreciationDelta - x.ImpairmentDelta <> l.RecoverableValue
            ORDER BY a.InventoryNumber);
        IF @Stale IS NOT NULL
        BEGIN
            DECLARE @StaleMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Valorile fișei ', @Stale, N' s-au schimbat între timp; reîncercați validarea.'));
            THROW 65403, @StaleMessage, 1;
        END;

        DECLARE @NoLife nvarchar(30) = (
            SELECT TOP (1) a.InventoryNumber
            FROM fa.AssetValueChangeLine AS l JOIN fa.Asset AS a ON a.Id = l.AssetId
            WHERE l.AssetValueChangeId = @Id AND a.Status = 4 AND l.RemainingLifeMonths IS NULL AND l.RecoverableValue > 0
            ORDER BY a.InventoryNumber);
        IF @NoLife IS NOT NULL
        BEGIN
            DECLARE @NoLifeMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Fișa ', @NoLife, N' este amortizată complet; reevaluarea cere durata rămasă nouă.'));
            THROW 65412, @NoLifeMessage, 1;
        END;

        UPDATE fa.AssetValueChange
        SET Number = @Number, Status = 3, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

        UPDATE l
        SET Amount = x.GrossDelta - x.DepreciationDelta - x.ImpairmentDelta, PriorAssetStatus = a.Status
        FROM fa.AssetValueChangeLine AS l
        JOIN @Deltas AS x ON x.LineId = l.Id AND x.BookCode = 'BOOK'
        JOIN fa.Asset AS a ON a.Id = l.AssetId;

        -- Regimurile reevaluate: durata noua (optionala, ca la modernizare) si cota istorica.
        INSERT INTO fa.AssetValueChangeBook (AssetValueChangeLineId, AssetBookId, OldUsefulLifeMonths, NewUsefulLifeMonths, OldDepreciationProfileId,
            OldSalvageValue, OldUnitsTotal, HistoricalDepreciation)
        SELECT l.Id, b.Id, b.UsefulLifeMonths,
               CASE WHEN l.RemainingLifeMonths IS NULL OR p.Method = 5 THEN b.UsefulLifeMonths
                    ELSE CAST(b.PriorDepreciationMonths + ISNULL(v.DepreciatedMonths, 0)
                              + CASE WHEN n.NextMonth < @Month THEN DATEDIFF(MONTH, n.NextMonth, @Month) ELSE 0 END + l.RemainingLifeMonths AS smallint) END,
               b.DepreciationProfileId, b.SalvageValue, b.UnitsTotal,
               COALESCE(
                   (SELECT TOP (1) h.HistoricalDepreciation
                    FROM fa.AssetValueChangeBook AS h
                    JOIN fa.AssetValueChangeLine AS hl ON hl.Id = h.AssetValueChangeLineId
                    JOIN fa.AssetValueChange AS hd ON hd.Id = hl.AssetValueChangeId
                    WHERE h.AssetBookId = b.Id AND hd.ChangeKind = 'REVALUATION' AND hd.Status = 3 AND h.HistoricalDepreciation IS NOT NULL
                    ORDER BY hd.ValidatedAt),
                   (SELECT s.Amount FROM fa.DepreciationSchedule AS s WHERE s.AssetBookId = b.Id AND s.IsCurrent = 1 AND s.PeriodMonth = @Month),
                   0)
        FROM @Deltas AS x
        JOIN fa.AssetValueChangeLine AS l ON l.Id = x.LineId
        JOIN fa.AssetBook AS b ON b.AssetId = l.AssetId AND b.BookCode = x.BookCode
        JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId
        LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = b.AssetId AND v.BookCode = b.BookCode
        OUTER APPLY (
            SELECT COALESCE(DATEADD(MONTH, 1, MAX(x2.PeriodDate)), DATEADD(MONTH, b.PriorDepreciationMonths, b.DepreciationStart)) AS NextMonth
            FROM (SELECT g.PeriodDate FROM fa.AssetLedger AS g
                  WHERE g.AssetId = b.AssetId AND g.BookCode = b.BookCode AND g.MovementType = 'DEPRECIATION'
                  GROUP BY g.PeriodDate
                  HAVING SUM(CAST(g.MonthsDelta AS int)) > 0 OR SUM(g.DepreciationDelta) <> 0) AS x2
        ) AS n;

        UPDATE b
        SET UsefulLifeMonths = x.NewUsefulLifeMonths, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        FROM fa.AssetBook AS b
        JOIN fa.AssetValueChangeBook AS x ON x.AssetBookId = b.Id
        JOIN fa.AssetValueChangeLine AS l ON l.Id = x.AssetValueChangeLineId AND l.AssetValueChangeId = @Id
        WHERE b.UsefulLifeMonths <> x.NewUsefulLifeMonths;

        INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DepreciationDelta, ImpairmentDelta, ReserveDelta, DocumentType,
            DocumentId, DocumentLineId, CreatedBy)
        SELECT l.AssetId, x.BookCode, @Month, 'REVALUATION', x.GrossDelta, x.DepreciationDelta, x.ImpairmentDelta, x.ReserveDelta,
               'FixedAssets.AssetValueChange', @Id, l.Id, @UserId
        FROM @Deltas AS x
        JOIN fa.AssetValueChangeLine AS l ON l.Id = x.LineId
        WHERE x.GrossDelta <> 0 OR x.DepreciationDelta <> 0 OR x.ImpairmentDelta <> 0 OR x.ReserveDelta <> 0;

        UPDATE a SET Status = 2, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        FROM fa.Asset AS a
        JOIN fa.AssetValueChangeLine AS l ON l.AssetId = a.Id AND l.AssetValueChangeId = @Id
        WHERE a.Status = 4 AND l.RemainingLifeMonths IS NOT NULL;

        EXEC fa.usp_AssetValueChange_Effects @CompanyId = @CompanyId, @Id = @Id;

        SELECT RowVersion FROM fa.AssetValueChange WHERE Id = @Id;
        RETURN;
    END;

    -- Deprecierea si reluarea (M4.3, 02.15 M4 3.2). Pe BOOK: suma din valoarea recuperabila (deprecierea = valoarea neta - valoarea recuperabila;
    -- reluarea = valoarea recuperabila - valoarea neta) sau introdusa direct; deprecierea cel mult valoarea neta (65420), reluarea cel mult ce a ramas
    -- din deprecierea sursa si cel mult deprecierea fisei (65421). Pe IFRS: deprecierea numai cu valoarea recuperabila (valoarea neta IFRS - valoarea
    -- recuperabila, daca e pozitiva), reluarea in limita deprecierii IFRS. TAX nu se modifica (deprecierea nu e deductibila). Jurnalul in luna efectului;
    -- planul nou il face aplicatia pe valoarea neta noua; suma finala ramane pe linie (Amount).
    IF @Kind IN ('IMPAIRMENT', 'IMPAIRMENT_REVERSAL')
    BEGIN
        DECLARE @Values TABLE (LineId bigint NOT NULL PRIMARY KEY, AssetId bigint NOT NULL, InventoryNumber nvarchar(30) NOT NULL, Net decimal(19,4) NOT NULL,
            Impairment decimal(19,4) NOT NULL, Amount decimal(19,4) NULL, Available decimal(19,4) NULL, RecoverableValue decimal(19,4) NULL);
        INSERT INTO @Values (LineId, AssetId, InventoryNumber, Net, Impairment, Amount, Available, RecoverableValue)
        SELECT l.Id, l.AssetId, a.InventoryNumber, n.Net, n.Impairment,
               CASE WHEN l.RecoverableValue IS NULL THEN l.Amount
                    WHEN @Kind = 'IMPAIRMENT' THEN n.Net - l.RecoverableValue
                    ELSE l.RecoverableValue - n.Net END,
               CASE WHEN @Kind = 'IMPAIRMENT_REVERSAL' THEN (
                   SELECT ISNULL(SUM(g.ImpairmentDelta), 0)
                   FROM fa.AssetLedger AS g
                   WHERE g.DocumentType = 'FixedAssets.AssetValueChange' AND g.AssetId = l.AssetId AND g.BookCode = 'BOOK'
                     AND (g.DocumentLineId = l.SourceLineId
                          OR g.DocumentLineId IN (SELECT x.Id FROM fa.AssetValueChangeLine AS x
                                                  WHERE x.SourceDocumentType = 'FixedAssets.AssetValueChange' AND x.SourceLineId = l.SourceLineId
                                                    AND x.Id <> l.Id))) END,
               l.RecoverableValue
        FROM fa.AssetValueChangeLine AS l
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = l.AssetId AND v.BookCode = 'BOOK'
        CROSS APPLY (SELECT ISNULL(v.GrossValue, 0) - ISNULL(v.AccumulatedDepreciation, 0) - ISNULL(v.Impairment, 0) AS Net,
                            ISNULL(v.Impairment, 0) AS Impairment) AS n
        WHERE l.AssetValueChangeId = @Id;

        IF @Kind = 'IMPAIRMENT_REVERSAL' AND EXISTS (
            SELECT 1 FROM fa.AssetValueChangeLine AS l JOIN fa.AssetValueChange AS s ON s.Id = l.SourceDocumentId
            WHERE l.AssetValueChangeId = @Id AND (s.Status <> 3 OR s.ChangeKind <> 'IMPAIRMENT'))
            THROW 65406, N'Deprecierea din care pleacă reluarea nu mai este validată.', 1;

        DECLARE @NoEffect nvarchar(30) = (SELECT TOP (1) InventoryNumber FROM @Values WHERE Amount IS NULL OR Amount <= 0 ORDER BY InventoryNumber);
        IF @NoEffect IS NOT NULL
        BEGIN
            DECLARE @NoEffectMessage nvarchar(2048) = core.fn_ThrowMessage(CASE WHEN @Kind = 'IMPAIRMENT'
                THEN CONCAT(N'Valoarea recuperabilă a fișei ', @NoEffect, N' nu este sub valoarea netă; nu există depreciere.')
                ELSE CONCAT(N'Valoarea recuperabilă a fișei ', @NoEffect, N' nu depășește valoarea netă; nu există reluare.') END);
            THROW 65410, @NoEffectMessage, 1;
        END;

        DECLARE @OverNet nvarchar(30) = (SELECT TOP (1) InventoryNumber FROM @Values WHERE @Kind = 'IMPAIRMENT' AND Amount > Net ORDER BY InventoryNumber);
        IF @OverNet IS NOT NULL
        BEGIN
            DECLARE @OverNetMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Deprecierea fișei ', @OverNet, N' depășește valoarea netă contabilă.'));
            THROW 65420, @OverNetMessage, 1;
        END;

        DECLARE @OverImpairment nvarchar(30) = (
            SELECT TOP (1) InventoryNumber FROM @Values
            WHERE @Kind = 'IMPAIRMENT_REVERSAL' AND (Amount > Available OR Amount > Impairment) ORDER BY InventoryNumber);
        IF @OverImpairment IS NOT NULL
        BEGIN
            DECLARE @OverImpairmentMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Reluarea fișei ', @OverImpairment,
                N' depășește deprecierea rămasă din documentul sursă.'));
            THROW 65421, @OverImpairmentMessage, 1;
        END;

        -- Plafonul reluarii (raspunsul 8 al expertului contabil, 12.12.2026): planul se recalculeaza pe valoarea neta dupa depreciere (exemplul M4 4.3),
        -- deci valoarea neta dupa reluare nu poate depasi valoarea neta pe care fisa ar fi avut-o fara depreciere. Planul nou e proportional cu valoarea
        -- ramasa (aceleasi luni), deci partea reluabila din deprecierea sursa scade cu amortizarea in aceeasi proportie: la fiecare amortizare BOOK,
        -- plafon × (1 - amortizarea / valoarea neta dinainte); deprecierea sursa il creste, reluarile ei (si stornarile lor) il ajusteaza (65422).
        IF @Kind = 'IMPAIRMENT_REVERSAL'
        BEGIN
            DECLARE @CapRows TABLE (Seq int IDENTITY(1, 1) PRIMARY KEY, LineId bigint NOT NULL, Depreciation decimal(19,4) NOT NULL,
                NetDelta decimal(19,4) NOT NULL, ChainImpairment decimal(19,4) NOT NULL);
            INSERT INTO @CapRows (LineId, Depreciation, NetDelta, ChainImpairment)
            SELECT l.Id, CASE WHEN g.MovementType = 'DEPRECIATION' THEN g.DepreciationDelta ELSE 0 END,
                   g.GrossDelta - g.DepreciationDelta - g.ImpairmentDelta,
                   CASE WHEN g.DocumentType = 'FixedAssets.AssetValueChange'
                             AND (g.DocumentLineId = l.SourceLineId
                                  OR g.DocumentLineId IN (SELECT x.Id FROM fa.AssetValueChangeLine AS x
                                                          WHERE x.SourceDocumentType = 'FixedAssets.AssetValueChange' AND x.SourceLineId = l.SourceLineId
                                                            AND x.Id <> l.Id))
                        THEN g.ImpairmentDelta ELSE 0 END
            FROM fa.AssetValueChangeLine AS l
            JOIN fa.AssetLedger AS g ON g.AssetId = l.AssetId AND g.BookCode = 'BOOK'
            WHERE l.AssetValueChangeId = @Id
            ORDER BY l.Id, g.Id;

            DECLARE @Caps TABLE (LineId bigint NOT NULL PRIMARY KEY, Cap decimal(19,4) NOT NULL);
            DECLARE @CapSeq int = 1, @CapLast int = (SELECT ISNULL(MAX(Seq), 0) FROM @CapRows), @CapLine bigint, @CapCurrent bigint = NULL,
                @Cap decimal(19,4) = 0, @CapNet decimal(19,4) = 0, @CapDepreciation decimal(19,4), @CapNetDelta decimal(19,4), @CapChain decimal(19,4);
            WHILE @CapSeq <= @CapLast
            BEGIN
                SELECT @CapLine = LineId, @CapDepreciation = Depreciation, @CapNetDelta = NetDelta, @CapChain = ChainImpairment
                FROM @CapRows WHERE Seq = @CapSeq;
                IF @CapCurrent IS NULL OR @CapLine <> @CapCurrent
                BEGIN
                    IF @CapCurrent IS NOT NULL INSERT INTO @Caps (LineId, Cap) VALUES (@CapCurrent, @Cap);
                    SELECT @CapCurrent = @CapLine, @Cap = 0, @CapNet = 0;
                END;

                IF @CapDepreciation <> 0 AND @Cap > 0
                    SET @Cap = CASE WHEN @CapNet <= 0 OR @CapDepreciation >= @CapNet THEN 0
                                    ELSE @Cap * (@CapNet - @CapDepreciation) / @CapNet END;
                SET @Cap = @Cap + @CapChain;
                IF @Cap < 0 SET @Cap = 0;
                SET @CapNet = @CapNet + @CapNetDelta;
                SET @CapSeq += 1;
            END;
            IF @CapCurrent IS NOT NULL INSERT INTO @Caps (LineId, Cap) VALUES (@CapCurrent, @Cap);

            DECLARE @OverCap nvarchar(30), @OverCapValue decimal(19,4);
            SELECT TOP (1) @OverCap = v.InventoryNumber, @OverCapValue = (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(ISNULL(c.Cap, 0), @AmountDecimals, @RoundingMode) AS rnd)
            FROM @Values AS v
            LEFT JOIN @Caps AS c ON c.LineId = v.LineId
            WHERE v.Amount > (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(ISNULL(c.Cap, 0), @AmountDecimals, @RoundingMode) AS rnd)
            ORDER BY v.InventoryNumber;
            IF @OverCap IS NOT NULL
            BEGIN
                DECLARE @OverCapMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Reluarea fișei ', @OverCap,
                    N' ar duce valoarea netă peste valoarea pe care fișa ar fi avut-o fără depreciere; se poate relua cel mult ',
                    FORMAT(@OverCapValue, 'N2', 'ro-RO'), N'.'));
                THROW 65422, @OverCapMessage, 1;
            END;
        END;

        UPDATE fa.AssetValueChange
        SET Number = @Number, Status = 3, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

        UPDATE l
        SET Amount = v.Amount, PriorAssetStatus = a.Status
        FROM fa.AssetValueChangeLine AS l
        JOIN @Values AS v ON v.LineId = l.Id
        JOIN fa.Asset AS a ON a.Id = l.AssetId;

        DECLARE @Sign int = CASE WHEN @Kind = 'IMPAIRMENT' THEN 1 ELSE -1 END;
        INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, ImpairmentDelta, DocumentType, DocumentId, DocumentLineId, CreatedBy)
        SELECT v.AssetId, 'BOOK', @Month, @Kind, @Sign * v.Amount, 'FixedAssets.AssetValueChange', @Id, v.LineId, @UserId
        FROM @Values AS v
        UNION ALL
        SELECT v.AssetId, 'IFRS', @Month, @Kind, @Sign * i.Amount, 'FixedAssets.AssetValueChange', @Id, v.LineId, @UserId
        FROM @Values AS v
        JOIN fa.AssetBook AS b ON b.AssetId = v.AssetId AND b.BookCode = 'IFRS'
        LEFT JOIN fa.vw_AssetBookBalance AS x WITH (NOEXPAND) ON x.AssetId = v.AssetId AND x.BookCode = 'IFRS'
        CROSS APPLY (SELECT CASE
            WHEN @Kind = 'IMPAIRMENT' AND v.RecoverableValue IS NOT NULL
                THEN ISNULL(x.GrossValue, 0) - ISNULL(x.AccumulatedDepreciation, 0) - ISNULL(x.Impairment, 0) - v.RecoverableValue
            WHEN @Kind = 'IMPAIRMENT_REVERSAL'
                THEN CASE WHEN v.Amount < ISNULL(x.Impairment, 0) THEN v.Amount ELSE ISNULL(x.Impairment, 0) END
            ELSE 0 END AS Amount) AS i
        WHERE i.Amount > 0;

        EXEC fa.usp_AssetValueChange_Effects @CompanyId = @CompanyId, @Id = @Id;

        SELECT RowVersion FROM fa.AssetValueChange WHERE Id = @Id;
        RETURN;
    END;

    -- Schimbarea estimarilor (M4.6): pe regimul liniei, durata totala noua = lunile amortizate + lunile pana la luna efectului + durata ramasa (ca la
    -- modernizare), profilul, valoarea reziduala si unitatile noi; pe TAX durata totala ramane in intervalul clasei (65440). Valorile vechi raman in
    -- fa.AssetValueChangeBook pentru stornare; fara jurnal si fara nota. Fisa amortizata complet cu durata noua revine in functiune.
    IF @Kind = 'ESTIMATE'
    BEGIN
        DECLARE @Estimates TABLE (
            LineId bigint NOT NULL PRIMARY KEY, AssetBookId bigint NOT NULL, AssetId bigint NOT NULL, BookCode varchar(4) NOT NULL, OldLife smallint NOT NULL,
            NewLife int NOT NULL, OldProfileId int NOT NULL, NewProfileId int NOT NULL, NewMethod tinyint NOT NULL, OldSalvage decimal(19,4) NOT NULL,
            NewSalvage decimal(19,4) NOT NULL, OldUnits decimal(19,4) NULL, NewUnits decimal(19,4) NULL, Net decimal(19,4) NOT NULL, ClassificationId int NULL);
        INSERT INTO @Estimates (LineId, AssetBookId, AssetId, BookCode, OldLife, NewLife, OldProfileId, NewProfileId, NewMethod, OldSalvage, NewSalvage, OldUnits,
            NewUnits, Net, ClassificationId)
        SELECT l.Id, b.Id, b.AssetId, b.BookCode, b.UsefulLifeMonths,
               CASE WHEN l.RemainingLifeMonths IS NULL OR np.Method = 5 THEN b.UsefulLifeMonths
                    ELSE b.PriorDepreciationMonths + ISNULL(v.DepreciatedMonths, 0)
                         + CASE WHEN n.NextMonth < @Month THEN DATEDIFF(MONTH, n.NextMonth, @Month) ELSE 0 END + l.RemainingLifeMonths END,
               b.DepreciationProfileId, np.Id, np.Method, b.SalvageValue, COALESCE(l.NewSalvageValue, b.SalvageValue), b.UnitsTotal,
               COALESCE(l.NewUnitsTotal, b.UnitsTotal),
               ISNULL(v.GrossValue, 0) - ISNULL(v.AccumulatedDepreciation, 0) - ISNULL(v.Impairment, 0), a.ClassificationId
        FROM fa.AssetValueChangeLine AS l
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        JOIN fa.AssetBook AS b WITH (UPDLOCK) ON b.AssetId = l.AssetId AND b.BookCode = l.BookCode
        JOIN fa.DepreciationProfile AS np ON np.Id = COALESCE(l.NewDepreciationProfileId, b.DepreciationProfileId)
        LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = b.AssetId AND v.BookCode = b.BookCode
        OUTER APPLY (
            SELECT COALESCE(DATEADD(MONTH, 1, MAX(x.PeriodDate)), DATEADD(MONTH, b.PriorDepreciationMonths, b.DepreciationStart)) AS NextMonth
            FROM (SELECT g.PeriodDate FROM fa.AssetLedger AS g
                  WHERE g.AssetId = b.AssetId AND g.BookCode = b.BookCode AND g.MovementType = 'DEPRECIATION'
                  GROUP BY g.PeriodDate
                  HAVING SUM(CAST(g.MonthsDelta AS int)) > 0 OR SUM(g.DepreciationDelta) <> 0) AS x
        ) AS n
        WHERE l.AssetValueChangeId = @Id;

        IF (SELECT COUNT(*) FROM @Estimates) <> (SELECT COUNT(*) FROM fa.AssetValueChangeLine WHERE AssetValueChangeId = @Id)
            THROW 65406, N'Regimul unei linii nu mai există pe fișă.', 1;
        IF EXISTS (SELECT 1 FROM @Estimates WHERE NewLife > 32767 OR (NewMethod NOT IN (4, 5) AND NewLife < 1))
            THROW 65406, N'Durata totală nouă nu este validă.', 1;
        IF EXISTS (SELECT 1 FROM @Estimates WHERE NewMethod = 4 AND (NewUnits IS NULL OR NewUnits <= 0))
            THROW 65406, N'Metoda pe unități produse cere totalul de unități estimat.', 1;
        IF EXISTS (SELECT 1 FROM @Estimates WHERE NewSalvage > Net AND NewSalvage <> OldSalvage)
            THROW 65406, N'Valoarea reziduală nouă depășește valoarea netă a regimului.', 1;

        DECLARE @EstimateTaxLife nvarchar(30) = (
            SELECT TOP (1) a.InventoryNumber
            FROM @Estimates AS e
            JOIN fa.Asset AS a ON a.Id = e.AssetId
            JOIN fa.AssetClassification AS c ON c.Id = e.ClassificationId
            WHERE e.BookCode = 'TAX' AND e.NewLife <> e.OldLife AND c.MinLifeYears IS NOT NULL
              AND (e.NewLife < CEILING(c.MinLifeYears * 12) OR (c.MaxLifeYears IS NOT NULL AND e.NewLife > FLOOR(c.MaxLifeYears * 12)))
            ORDER BY a.InventoryNumber);
        IF @EstimateTaxLife IS NOT NULL
        BEGIN
            DECLARE @EstimateTaxMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Durata fiscală totală nouă a fișei ', @EstimateTaxLife,
                N' este în afara intervalului clasei din catalog (HG 2139/2004).'));
            THROW 65440, @EstimateTaxMessage, 1;
        END;

        UPDATE fa.AssetValueChange
        SET Number = @Number, Status = 3, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

        UPDATE l SET PriorAssetStatus = a.Status
        FROM fa.AssetValueChangeLine AS l JOIN fa.Asset AS a ON a.Id = l.AssetId
        WHERE l.AssetValueChangeId = @Id;

        INSERT INTO fa.AssetValueChangeBook (AssetValueChangeLineId, AssetBookId, OldUsefulLifeMonths, NewUsefulLifeMonths, OldDepreciationProfileId,
            OldSalvageValue, OldUnitsTotal)
        SELECT LineId, AssetBookId, OldLife, CAST(NewLife AS smallint), OldProfileId, OldSalvage, OldUnits
        FROM @Estimates;

        UPDATE b
        SET UsefulLifeMonths = CAST(e.NewLife AS smallint), DepreciationProfileId = e.NewProfileId, SalvageValue = e.NewSalvage, UnitsTotal = e.NewUnits,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        FROM fa.AssetBook AS b
        JOIN @Estimates AS e ON e.AssetBookId = b.Id;

        UPDATE a SET Status = 2, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        FROM fa.Asset AS a
        WHERE a.Status = 4 AND EXISTS (SELECT 1 FROM fa.AssetValueChangeLine AS l
                                       WHERE l.AssetValueChangeId = @Id AND l.AssetId = a.Id AND l.RemainingLifeMonths IS NOT NULL);

        EXEC fa.usp_AssetValueChange_Effects @CompanyId = @CompanyId, @Id = @Id;

        SELECT RowVersion FROM fa.AssetValueChange WHERE Id = @Id;
        RETURN;
    END;

    -- Reclasificarea (M4.6): fisa trece in grupa (si clasa) noua; pe fiecare regim cu sold, RECLASS_OUT scoate valoarea, amortizarea, deprecierea si
    -- rezerva din grupa veche si RECLASS_IN le pune in cea noua, in luna efectului (suma neta zero); nota muta soldurile intre conturile grupelor.
    -- Grupa si clasa vechi raman pe linie pentru stornare.
    IF @Kind = 'RECLASS'
    BEGIN
        IF EXISTS (SELECT 1 FROM fa.AssetValueChangeLine AS l JOIN fa.Asset AS a ON a.Id = l.AssetId
                   WHERE l.AssetValueChangeId = @Id AND a.AssetGroupId = l.NewAssetGroupId)
            THROW 65450, N'Grupa nouă este aceeași cu grupa curentă a fișei.', 1;

        -- Corectarea incadrarii (cauza 2, raspunsul 9 al expertului contabil): pe TAX durata totala (lunile amortizate + lunile pana la luna efectului +
        -- durata ramasa noua, ori durata de acum fara durata noua) trebuie sa fie in intervalul clasei corecte (65440). Durata schimbata ramane in
        -- fa.AssetValueChangeBook pentru stornare; pe metoda liniara, diferenta de amortizare fiscala a anilor anteriori (amortizarea cu durata noua a
        -- lunilor dinainte de 1 ianuarie al anului efectului minus cea realizata atunci) ramane pe linie, informativa. Cauza lipsa (ciorne vechi) = 1.
        DECLARE @TaxFix TABLE (LineId bigint NOT NULL PRIMARY KEY, AssetBookId bigint NOT NULL, AssetId bigint NOT NULL, OldLife smallint NOT NULL,
            NewLife int NOT NULL, OldProfileId int NOT NULL, OldSalvage decimal(19,4) NOT NULL, OldUnits decimal(19,4) NULL, Method tinyint NOT NULL,
            Base decimal(19,4) NOT NULL, PriorMonths int NOT NULL, PriorDepreciation decimal(19,4) NOT NULL, ClassificationId int NULL);
        INSERT INTO @TaxFix (LineId, AssetBookId, AssetId, OldLife, NewLife, OldProfileId, OldSalvage, OldUnits, Method, Base, PriorMonths, PriorDepreciation,
            ClassificationId)
        SELECT l.Id, b.Id, b.AssetId, b.UsefulLifeMonths,
               CASE WHEN l.RemainingLifeMonths IS NULL THEN b.UsefulLifeMonths
                    ELSE b.PriorDepreciationMonths + ISNULL(v.DepreciatedMonths, 0)
                         + CASE WHEN n.NextMonth < @Month THEN DATEDIFF(MONTH, n.NextMonth, @Month) ELSE 0 END + l.RemainingLifeMonths END,
               b.DepreciationProfileId, b.SalvageValue, b.UnitsTotal, p.Method, ISNULL(v.GrossValue, 0) - b.SalvageValue,
               b.PriorDepreciationMonths + ISNULL(y.Months, 0), ISNULL(y.Depreciation, 0), COALESCE(l.NewClassificationId, a.ClassificationId)
        FROM fa.AssetValueChangeLine AS l
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        JOIN fa.AssetBook AS b WITH (UPDLOCK) ON b.AssetId = l.AssetId AND b.BookCode = 'TAX'
        JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId
        LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = b.AssetId AND v.BookCode = b.BookCode
        OUTER APPLY (
            SELECT COALESCE(DATEADD(MONTH, 1, MAX(x.PeriodDate)), DATEADD(MONTH, b.PriorDepreciationMonths, b.DepreciationStart)) AS NextMonth
            FROM (SELECT g.PeriodDate FROM fa.AssetLedger AS g
                  WHERE g.AssetId = b.AssetId AND g.BookCode = b.BookCode AND g.MovementType = 'DEPRECIATION'
                  GROUP BY g.PeriodDate
                  HAVING SUM(CAST(g.MonthsDelta AS int)) > 0 OR SUM(g.DepreciationDelta) <> 0) AS x
        ) AS n
        OUTER APPLY (
            SELECT SUM(CASE WHEN g.MovementType = 'DEPRECIATION' THEN CAST(g.MonthsDelta AS int) ELSE 0 END) AS Months,
                   SUM(g.DepreciationDelta) AS Depreciation
            FROM fa.AssetLedger AS g
            WHERE g.AssetId = b.AssetId AND g.BookCode = b.BookCode AND g.PeriodDate < DATEFROMPARTS(YEAR(@Month), 1, 1)
              AND g.MovementType NOT IN ('RECLASS_OUT', 'RECLASS_IN')
        ) AS y
        WHERE l.AssetValueChangeId = @Id AND l.ReclassCause = 2;

        DECLARE @FixLife nvarchar(30) = (
            SELECT TOP (1) a.InventoryNumber
            FROM @TaxFix AS f
            JOIN fa.Asset AS a ON a.Id = f.AssetId
            JOIN fa.AssetClassification AS c ON c.Id = f.ClassificationId
            WHERE c.MinLifeYears IS NOT NULL
              AND (f.NewLife < CEILING(c.MinLifeYears * 12) OR (c.MaxLifeYears IS NOT NULL AND f.NewLife > FLOOR(c.MaxLifeYears * 12)))
            ORDER BY a.InventoryNumber);
        IF @FixLife IS NOT NULL
        BEGIN
            DECLARE @FixLifeMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Durata fiscală totală a fișei ', @FixLife,
                N' este în afara intervalului clasei corecte (HG 2139/2004); la corectarea încadrării dați durata fiscală rămasă nouă.'));
            THROW 65440, @FixLifeMessage, 1;
        END;
        IF EXISTS (SELECT 1 FROM @TaxFix WHERE NewLife > 32767 OR NewLife < 1)
            THROW 65406, N'Durata fiscală totală nouă nu este validă.', 1;

        UPDATE fa.AssetValueChange
        SET Number = @Number, Status = 3, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;

        UPDATE l
        SET PriorAssetStatus = a.Status, OldAssetGroupId = a.AssetGroupId, OldClassificationId = a.ClassificationId
        FROM fa.AssetValueChangeLine AS l JOIN fa.Asset AS a ON a.Id = l.AssetId
        WHERE l.AssetValueChangeId = @Id;

        INSERT INTO fa.AssetValueChangeBook (AssetValueChangeLineId, AssetBookId, OldUsefulLifeMonths, NewUsefulLifeMonths, OldDepreciationProfileId,
            OldSalvageValue, OldUnitsTotal)
        SELECT LineId, AssetBookId, OldLife, CAST(NewLife AS smallint), OldProfileId, OldSalvage, OldUnits
        FROM @TaxFix
        WHERE NewLife <> OldLife;

        UPDATE b
        SET UsefulLifeMonths = CAST(f.NewLife AS smallint), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        FROM fa.AssetBook AS b
        JOIN @TaxFix AS f ON f.AssetBookId = b.Id
        WHERE f.NewLife <> f.OldLife;

        UPDATE l
        SET TaxPriorYearsDifference = CASE WHEN f.PriorMonths >= f.NewLife THEN f.Base ELSE (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(f.Base * f.PriorMonths / f.NewLife, @AmountDecimals, @RoundingMode) AS rnd) END
                                      - f.PriorDepreciation
        FROM fa.AssetValueChangeLine AS l
        JOIN @TaxFix AS f ON f.LineId = l.Id
        WHERE f.NewLife <> f.OldLife AND f.Method = 1 AND f.PriorMonths > 0;

        UPDATE a
        SET AssetGroupId = l.NewAssetGroupId, ClassificationId = COALESCE(l.NewClassificationId, a.ClassificationId), ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        FROM fa.Asset AS a
        JOIN fa.AssetValueChangeLine AS l ON l.AssetId = a.Id AND l.AssetValueChangeId = @Id;

        INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DepreciationDelta, ImpairmentDelta, ReserveDelta, DocumentType,
            DocumentId, DocumentLineId, CreatedBy)
        SELECT l.AssetId, v.BookCode, @Month, m.MovementType, m.Sign * v.GrossValue, m.Sign * v.AccumulatedDepreciation, m.Sign * v.Impairment,
               m.Sign * v.RevaluationReserve, 'FixedAssets.AssetValueChange', @Id, l.Id, @UserId
        FROM fa.AssetValueChangeLine AS l
        JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = l.AssetId
        CROSS JOIN (VALUES ('RECLASS_OUT', -1), ('RECLASS_IN', 1)) AS m (MovementType, Sign)
        WHERE l.AssetValueChangeId = @Id
          AND (v.GrossValue <> 0 OR v.AccumulatedDepreciation <> 0 OR v.Impairment <> 0 OR v.RevaluationReserve <> 0);

        EXEC fa.usp_AssetValueChange_Effects @CompanyId = @CompanyId, @Id = @Id;

        SELECT RowVersion FROM fa.AssetValueChange WHERE Id = @Id;
        RETURN;
    END;

    IF @Kind <> 'IMPROVEMENT'
        THROW 65406, N'Acest fel de document nu se poate valida încă.', 1;

    -- Regimurile fiselor, cu valorile curente si luna de la care continua planul (dupa ultima luna amortizata neta).
    DECLARE @Books TABLE (
        LineId bigint NOT NULL, AssetBookId bigint NOT NULL PRIMARY KEY, AssetId bigint NOT NULL, BookCode varchar(4) NOT NULL,
        Method tinyint NOT NULL, UsefulLifeMonths smallint NOT NULL, Elapsed int NOT NULL, NextMonth date NULL, Remaining decimal(19,4) NOT NULL,
        AsComponent bit NOT NULL, RemainingLifeMonths smallint NULL);
    INSERT INTO @Books (LineId, AssetBookId, AssetId, BookCode, Method, UsefulLifeMonths, Elapsed, NextMonth, Remaining, AsComponent, RemainingLifeMonths)
    SELECT l.Id, b.Id, b.AssetId, b.BookCode, p.Method, b.UsefulLifeMonths, b.PriorDepreciationMonths + ISNULL(v.DepreciatedMonths, 0),
           COALESCE(DATEADD(MONTH, 1, d.LastMonth), DATEADD(MONTH, b.PriorDepreciationMonths, b.DepreciationStart)),
           ISNULL(v.GrossValue, 0) - ISNULL(v.AccumulatedDepreciation, 0) - ISNULL(v.Impairment, 0) - b.SalvageValue, l.AsComponent, l.RemainingLifeMonths
    FROM fa.AssetValueChangeLine AS l
    JOIN fa.AssetBook AS b ON b.AssetId = l.AssetId
    JOIN fa.DepreciationProfile AS p ON p.Id = b.DepreciationProfileId
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = b.AssetId AND v.BookCode = b.BookCode
    OUTER APPLY (
        SELECT MAX(x.PeriodDate) AS LastMonth
        FROM (SELECT g.PeriodDate FROM fa.AssetLedger AS g
              WHERE g.AssetId = b.AssetId AND g.BookCode = b.BookCode AND g.MovementType = 'DEPRECIATION'
              GROUP BY g.PeriodDate
              HAVING SUM(CAST(g.MonthsDelta AS int)) > 0 OR SUM(g.DepreciationDelta) <> 0) AS x
    ) AS d
    WHERE l.AssetValueChangeId = @Id;

    DECLARE @FullyDepreciated nvarchar(30) = (
        SELECT TOP (1) a.InventoryNumber
        FROM fa.AssetValueChangeLine AS l
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        WHERE l.AssetValueChangeId = @Id AND l.AsComponent = 0 AND l.RemainingLifeMonths IS NULL
          AND (a.Status = 4 OR EXISTS (SELECT 1 FROM @Books AS k WHERE k.LineId = l.Id AND k.Method <> 5 AND k.Remaining <= 0))
        ORDER BY a.InventoryNumber);
    IF @FullyDepreciated IS NOT NULL
    BEGIN
        DECLARE @LifeMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Fișa ', @FullyDepreciated, N' este amortizată complet; modernizarea cere durata rămasă nouă.'));
        THROW 65412, @LifeMessage, 1;
    END;

    DECLARE @TaxLife nvarchar(30) = (
        SELECT TOP (1) a.InventoryNumber
        FROM @Books AS k
        JOIN fa.Asset AS a ON a.Id = k.AssetId
        JOIN fa.AssetClassification AS c ON c.Id = a.ClassificationId
        WHERE k.BookCode = 'TAX' AND k.AsComponent = 0 AND k.RemainingLifeMonths IS NOT NULL AND c.MaxLifeYears IS NOT NULL
          AND k.RemainingLifeMonths > c.MaxLifeYears * 12
        ORDER BY a.InventoryNumber);
    IF @TaxLife IS NOT NULL
    BEGIN
        DECLARE @TaxLifeMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Durata fiscală nouă a fișei ', @TaxLife, N' depășește durata maximă a clasei.'));
        THROW 65440, @TaxLifeMessage, 1;
    END;

    UPDATE fa.AssetValueChange
    SET Number = @Number, Status = 3, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    UPDATE l
    SET PriorAssetStatus = a.Status
    FROM fa.AssetValueChangeLine AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    WHERE l.AssetValueChangeId = @Id;

    -- Durata noua pe regimurile fisei modernizate (nu pe componenta, care isi primeste durata la creare).
    INSERT INTO fa.AssetValueChangeBook (AssetValueChangeLineId, AssetBookId, OldUsefulLifeMonths, NewUsefulLifeMonths, OldDepreciationProfileId,
        OldSalvageValue, OldUnitsTotal)
    SELECT k.LineId, b.Id, b.UsefulLifeMonths,
           CAST(k.Elapsed + CASE WHEN k.NextMonth IS NOT NULL AND k.NextMonth < @Month THEN DATEDIFF(MONTH, k.NextMonth, @Month) ELSE 0 END
                + k.RemainingLifeMonths AS smallint),
           b.DepreciationProfileId, b.SalvageValue, b.UnitsTotal
    FROM @Books AS k
    JOIN fa.AssetBook AS b ON b.Id = k.AssetBookId
    WHERE k.AsComponent = 0 AND k.RemainingLifeMonths IS NOT NULL AND k.Method <> 5;

    UPDATE b
    SET UsefulLifeMonths = x.NewUsefulLifeMonths, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.AssetBook AS b
    JOIN fa.AssetValueChangeBook AS x ON x.AssetBookId = b.Id
    JOIN fa.AssetValueChangeLine AS l ON l.Id = x.AssetValueChangeLineId AND l.AssetValueChangeId = @Id;

    -- Componentele noi.
    DECLARE @Components TABLE (LineId bigint NOT NULL PRIMARY KEY, AssetId bigint NOT NULL);
    MERGE INTO fa.Asset AS target
    USING (
        SELECT l.Id AS LineId, p.CompanyId, COALESCE(l.ComponentName, p.Name) AS Name, p.AssetGroupId, p.ClassificationId, p.AcquisitionModeId, p.Id AS ParentId,
               ISNULL((SELECT MAX(c.ComponentNo) FROM fa.Asset AS c WHERE c.ParentAssetId = p.Id), 0)
                   + ROW_NUMBER() OVER (PARTITION BY p.Id ORDER BY l.LineNumber) AS ComponentNo,
               p.IsLeased
        FROM fa.AssetValueChangeLine AS l
        JOIN fa.Asset AS p ON p.Id = l.AssetId
        WHERE l.AssetValueChangeId = @Id AND l.AsComponent = 1
    ) AS s ON 1 = 0
    WHEN NOT MATCHED THEN
        INSERT (CompanyId, Name, AssetGroupId, ClassificationId, AcquisitionModeId, Status, IntakeDate, CommissioningDate, ParentAssetId, ComponentNo,
            IsLeased, CreatedBy)
        VALUES (s.CompanyId, s.Name, s.AssetGroupId, s.ClassificationId, s.AcquisitionModeId, 0, @Date, @Date, s.ParentId, s.ComponentNo, s.IsLeased,
            @UserId)
    OUTPUT s.LineId, inserted.Id INTO @Components (LineId, AssetId);

    IF EXISTS (SELECT 1 FROM @Components)
    BEGIN
        UPDATE l SET ComponentAssetId = c.AssetId
        FROM fa.AssetValueChangeLine AS l
        JOIN @Components AS c ON c.LineId = l.Id;

        DECLARE @NewAssets core.BigIdList;
        INSERT INTO @NewAssets (Id) SELECT AssetId FROM @Components;
        DECLARE @Numbers TABLE (AssetId bigint NOT NULL PRIMARY KEY, InventoryNumber nvarchar(30) NOT NULL);
        INSERT INTO @Numbers (AssetId, InventoryNumber)
        EXEC fa.usp_Asset_AssignInventoryNumbers @CompanyId = @CompanyId, @UserId = @UserId, @AssetIds = @NewAssets;

        UPDATE a SET Status = 2, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        FROM fa.Asset AS a JOIN @Components AS c ON c.AssetId = a.Id;

        DECLARE @NoneProfile int = (SELECT Id FROM fa.DepreciationProfile WHERE CodeKey = 'NONE');
        INSERT INTO fa.AssetBook (AssetId, BookCode, DepreciationProfileId, UsefulLifeMonths, DepreciationStart, SalvageValue, UnitsTotal, CreatedBy)
        SELECT c.AssetId, b.BookCode, CASE WHEN b.BookCode = 'TAX' THEN @NoneProfile ELSE b.DepreciationProfileId END,
               CASE WHEN b.BookCode = 'TAX' THEN 0 ELSE l.RemainingLifeMonths END, CASE WHEN b.BookCode = 'TAX' THEN NULL ELSE @Month END, 0,
               CASE WHEN b.BookCode = 'TAX' THEN NULL ELSE b.UnitsTotal END, @UserId
        FROM @Components AS c
        JOIN fa.AssetValueChangeLine AS l ON l.Id = c.LineId
        JOIN fa.AssetBook AS b ON b.AssetId = l.AssetId;

        INSERT INTO fa.AssetPlacement (AssetId, ValidFrom, LocationId, ResponsibleEmployeeId, CostCenterId, DepartmentId, SourceDocumentType, SourceDocumentId,
            CreatedBy, CustodyId)
        SELECT c.AssetId, @Date, p.LocationId, p.ResponsibleEmployeeId, p.CostCenterId, p.DepartmentId, 'FixedAssets.AssetValueChange', @Id, @UserId,
               p.CustodyId
        FROM @Components AS c
        JOIN fa.AssetValueChangeLine AS l ON l.Id = c.LineId
        CROSS APPLY (SELECT TOP (1) x.LocationId, x.ResponsibleEmployeeId, x.CostCenterId, x.DepartmentId, x.CustodyId
                     FROM fa.AssetPlacement AS x WHERE x.AssetId = l.AssetId ORDER BY x.ValidFrom DESC) AS p;
    END;

    -- Jurnalul: pe fisa modernizata toate regimurile; cu componenta, BOOK si IFRS pe componenta si TAX pe parinte.
    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DocumentType, DocumentId, DocumentLineId, CreatedBy)
    SELECT CASE WHEN l.AsComponent = 1 AND b.BookCode <> 'TAX' THEN l.ComponentAssetId ELSE l.AssetId END, b.BookCode, @Month, 'IMPROVEMENT', l.Amount,
           'FixedAssets.AssetValueChange', @Id, l.Id, @UserId
    FROM fa.AssetValueChangeLine AS l
    JOIN fa.AssetBook AS b ON b.AssetId = l.AssetId
    WHERE l.AssetValueChangeId = @Id;

    -- Fisa amortizata complet revine in functiune.
    UPDATE a SET Status = 2, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN @Assets AS s ON s.Id = a.Id
    WHERE a.Status = 4;

    EXEC fa.usp_AssetValueChange_Effects @CompanyId = @CompanyId, @Id = @Id;

    SELECT RowVersion FROM fa.AssetValueChange WHERE Id = @Id;
END;
