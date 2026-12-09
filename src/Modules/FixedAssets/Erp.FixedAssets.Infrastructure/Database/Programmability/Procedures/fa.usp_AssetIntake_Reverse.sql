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
    -- Intoarce fisele si valorile stornate pe regim, pentru evenimentul MijlocFixAnulat.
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
               WHERE NOT (g.DocumentType = 'FixedAssets.AssetIntake' AND g.DocumentId = @Id))
        THROW 65010, N'Fișele intrării au documente ulterioare (amortizare, modificări, ieșiri); stornați-le întâi pe acelea.', 1;

    IF EXISTS (SELECT 1 FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK)
               JOIN @Assets AS i ON i.Id = a.ParentAssetId
               WHERE NOT EXISTS (SELECT 1 FROM @Assets AS x WHERE x.Id = a.Id) AND a.Status NOT IN (0, 9))
        THROW 65110, N'O fișă a intrării are componente adăugate ulterior; stornați întâi componentele.', 1;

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
END;
