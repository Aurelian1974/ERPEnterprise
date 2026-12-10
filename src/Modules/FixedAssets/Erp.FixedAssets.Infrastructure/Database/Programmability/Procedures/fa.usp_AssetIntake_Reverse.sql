CREATE OR ALTER PROCEDURE fa.usp_AssetIntake_Reverse
    @CompanyId     int,
    @UserId        int,
    @Id            bigint,
    @RowVersion    binary(8),
    @ReversalDate  date,
    @Reason        nvarchar(500)
AS
BEGIN
    -- Stornarea unei intrari validate (02.15 M2 3.4, 4.4, 5.1), in tranzactia aplicatiei: posibila doar cat fisele nu au alte documente in jurnal
    -- (amortizare, modificari, iesiri: 65010) si nu au componente intrate prin alte documente (65110). Fisele trec in starea 9 Anulata si isi pastreaza
    -- numarul (M1 3.8); jurnalul primeste randurile intrarii cu semn opus, in luna stornarii; locul se inchide la data stornarii.
    -- Intoarce fisele si valorile stornate pe regim, pentru evenimentul MijlocFixAnulat, apoi PIF-urile stornate sau anulate odata cu intrarea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @DocumentDate date;
    SELECT @Status = Status, @Current = RowVersion, @DocumentDate = DocumentDate
    FROM fa.AssetIntake WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Intrarea nu există în firma curentă.', 1;
    IF @Status <> 2
        THROW 65115, N'Doar o intrare validată se stornează.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Intrarea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;
    IF @ReversalDate < @DocumentDate
        THROW 65116, N'Data stornării nu poate fi înaintea datei intrării.', 1;

    DECLARE @Assets core.BigIdList;
    INSERT INTO @Assets (Id) SELECT AssetId FROM fa.AssetIntakeLine WHERE AssetIntakeId = @Id;

    -- Blocarea fiselor si a jurnalului lor, ca o amortizare simultana sa astepte stornarea.
    IF EXISTS (SELECT 1 FROM fa.AssetLedger AS g WITH (UPDLOCK, HOLDLOCK)
               JOIN @Assets AS i ON i.Id = g.AssetId
               WHERE NOT (g.DocumentType = 'FixedAssets.AssetIntake' AND g.DocumentId = @Id)
                 -- amortizarea stornata (neta zero pe luna si regim) nu mai blocheaza (pasul M3.5)
                 AND NOT (g.MovementType = 'DEPRECIATION' AND NOT EXISTS (
                     SELECT 1 FROM fa.AssetLedger AS d
                     WHERE d.AssetId = g.AssetId AND d.BookCode = g.BookCode AND d.PeriodDate = g.PeriodDate AND d.MovementType = 'DEPRECIATION'
                     HAVING SUM(CAST(d.MonthsDelta AS int)) <> 0 OR SUM(d.DepreciationDelta) <> 0)))
        THROW 65010, N'Fișele intrării au documente ulterioare (amortizare, modificări, ieșiri); stornați-le întâi pe acelea.', 1;

    IF EXISTS (SELECT 1 FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK)
               JOIN @Assets AS i ON i.Id = a.ParentAssetId
               WHERE NOT EXISTS (SELECT 1 FROM @Assets AS x WHERE x.Id = a.Id) AND a.Status NOT IN (0, 9))
        THROW 65110, N'O fișă a intrării are componente adăugate ulterior; stornați întâi componentele.', 1;

    -- PIF-urile fiselor (M2.3): cele care cuprind numai fise ale acestei intrari se storneaza odata cu ea (ciornele se anuleaza); un PIF care cuprinde
    -- si fise din alte intrari se storneaza intai separat (65010). Legaturile lor le dezactiveaza aplicatia (al patrulea set de rezultate).
    DECLARE @Commissionings TABLE (Id bigint NOT NULL PRIMARY KEY);
    INSERT INTO @Commissionings (Id)
    SELECT DISTINCT c.Id
    FROM fa.AssetCommissioning AS c WITH (UPDLOCK, HOLDLOCK)
    JOIN fa.AssetCommissioningLine AS l ON l.AssetCommissioningId = c.Id
    JOIN @Assets AS i ON i.Id = l.AssetId
    WHERE c.Status IN (1, 2);

    IF EXISTS (SELECT 1 FROM fa.AssetCommissioningLine AS l JOIN @Commissionings AS c ON c.Id = l.AssetCommissioningId
               WHERE NOT EXISTS (SELECT 1 FROM @Assets AS i WHERE i.Id = l.AssetId))
        THROW 65010, N'Un PIF cuprinde și fișe din alte intrări; stornați întâi PIF-ul.', 1;

    UPDATE c
    SET Status = CASE WHEN c.Status = 1 THEN 4 ELSE 3 END,
        ReversalDate = CASE WHEN c.Status = 2 THEN @ReversalDate END,
        ReversalReason = CASE WHEN c.Status = 2 THEN @Reason END,
        ReversedAt = CASE WHEN c.Status = 2 THEN SYSUTCDATETIME() END,
        ReversedBy = CASE WHEN c.Status = 2 THEN @UserId END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.AssetCommissioning AS c
    JOIN @Commissionings AS x ON x.Id = c.Id;

    UPDATE fa.AssetIntake
    SET Status = 3, ReversalDate = @ReversalDate, ReversalReason = @Reason, ReversedAt = SYSUTCDATETIME(), ReversedBy = @UserId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    UPDATE a
    SET Status = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN @Assets AS i ON i.Id = a.Id;

    UPDATE p
    SET ValidTo = @ReversalDate
    FROM fa.AssetPlacement AS p
    JOIN @Assets AS i ON i.Id = p.AssetId
    WHERE p.ValidTo IS NULL;

    DECLARE @Reversed TABLE (AssetId bigint NOT NULL, BookCode varchar(4) NOT NULL, GrossValue decimal(19,4) NOT NULL, PriorDepreciation decimal(19,4) NOT NULL);
    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DepreciationDelta, ImpairmentDelta, ReserveDelta, UnitsDelta,
        MonthsDelta, DocumentType, DocumentId, DocumentLineId, CreatedBy)
    OUTPUT inserted.AssetId, inserted.BookCode, inserted.GrossDelta, inserted.DepreciationDelta INTO @Reversed
    SELECT g.AssetId, g.BookCode, DATEFROMPARTS(YEAR(@ReversalDate), MONTH(@ReversalDate), 1), g.MovementType, -g.GrossDelta, -g.DepreciationDelta,
           -g.ImpairmentDelta, -g.ReserveDelta, -g.UnitsDelta, -g.MonthsDelta, g.DocumentType, g.DocumentId, g.DocumentLineId, @UserId
    FROM fa.AssetLedger AS g
    WHERE g.DocumentType = 'FixedAssets.AssetIntake' AND g.DocumentId = @Id;

    SELECT l.AssetId, l.LineNumber, a.InventoryNumber, a.AssetGroupId, a.ClassificationId, a.ParentAssetId, l.CostCenterId
    FROM fa.AssetIntakeLine AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    WHERE l.AssetIntakeId = @Id
    ORDER BY l.LineNumber;

    SELECT AssetId, BookCode, SUM(GrossValue) AS GrossValue, SUM(PriorDepreciation) AS PriorDepreciation
    FROM @Reversed
    GROUP BY AssetId, BookCode
    ORDER BY AssetId, BookCode;

    SELECT RowVersion FROM fa.AssetIntake WHERE Id = @Id;

    SELECT Id FROM @Commissionings ORDER BY Id;
END;
