CREATE OR ALTER PROCEDURE fa.usp_AssetValueChange_Reverse
    @CompanyId     int,
    @UserId        int,
    @Id            bigint,
    @RowVersion    binary(8),
    @ReversalDate  date,
    @Reason        nvarchar(500)
AS
BEGIN
    -- Stornarea documentului de modificare a valorii (02.15 M4 2 regula 3), in tranzactia aplicatiei (SP-03): numai daca e ultima operatie pe fise si pe
    -- componentele create (65490, fara operatie sau amortizare validate dupa el). Efectele (fa.usp_AssetValueChange_Effects) se intorc inaintea
    -- stornarii; jurnalul primeste randurile cu semn opus, in aceleasi luni; estimarile regimurilor (fa.AssetValueChangeBook) si starea fiselor revin;
    -- componentele create trec in starea 9 (Anulata) si isi pierd locul. Planul il refac aplicatia. Intoarce efectele, apoi RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Date date, @Month date, @ValidatedAt datetime2(3);
    SELECT @Status = Status, @Current = RowVersion, @Date = DocumentDate, @Month = EffectiveMonth, @ValidatedAt = ValidatedAt
    FROM fa.AssetValueChange WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Documentul nu există în firma curentă.', 1;
    IF @Status <> 3
        THROW 65405, N'Se stornează numai un document validat.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Documentul a fost modificat între timp de alt utilizator; reîncărcați documentul.', 1;
    IF @ReversalDate < @Date
        THROW 65406, N'Data stornării nu poate fi înaintea datei documentului.', 1;

    DECLARE @Assets fa.AssetIdList;
    INSERT INTO @Assets (Id)
    SELECT AssetId FROM fa.AssetValueChangeLine WHERE AssetValueChangeId = @Id
    UNION
    SELECT ComponentAssetId FROM fa.AssetValueChangeLine WHERE AssetValueChangeId = @Id AND ComponentAssetId IS NOT NULL;
    IF EXISTS (SELECT 1 FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK) JOIN @Assets AS s ON s.Id = a.Id WHERE a.Status NOT IN (2, 3, 4))
        THROW 65401, N'O fișă a documentului nu mai este activă (ieșită, compusă sau anulată); documentul nu se mai stornează.', 1;

    EXEC fa.usp_AssetOperation_Check @Assets = @Assets, @EffectiveDate = @Month, @DocumentType = 'FixedAssets.AssetValueChange', @DocumentId = @Id,
        @ValidatedAt = @ValidatedAt;

    EXEC fa.usp_AssetValueChange_Effects @CompanyId = @CompanyId, @Id = @Id;

    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DepreciationDelta, ImpairmentDelta, ReserveDelta, UnitsDelta,
        MonthsDelta, DocumentType, DocumentId, DocumentLineId, CreatedBy)
    SELECT g.AssetId, g.BookCode, g.PeriodDate, g.MovementType, -g.GrossDelta, -g.DepreciationDelta, -g.ImpairmentDelta, -g.ReserveDelta, -g.UnitsDelta,
           -g.MonthsDelta, g.DocumentType, g.DocumentId, g.DocumentLineId, @UserId
    FROM fa.AssetLedger AS g
    WHERE g.DocumentType = 'FixedAssets.AssetValueChange' AND g.DocumentId = @Id;

    UPDATE b
    SET UsefulLifeMonths = x.OldUsefulLifeMonths, DepreciationProfileId = x.OldDepreciationProfileId, SalvageValue = x.OldSalvageValue,
        UnitsTotal = x.OldUnitsTotal, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.AssetBook AS b
    JOIN fa.AssetValueChangeBook AS x ON x.AssetBookId = b.Id
    JOIN fa.AssetValueChangeLine AS l ON l.Id = x.AssetValueChangeLineId AND l.AssetValueChangeId = @Id;

    -- Reclasificarea (M4.6): fisa revine in grupa si clasa de dinaintea validarii.
    UPDATE a
    SET AssetGroupId = l.OldAssetGroupId, ClassificationId = l.OldClassificationId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN fa.AssetValueChangeLine AS l ON l.AssetId = a.Id AND l.AssetValueChangeId = @Id
    WHERE l.OldAssetGroupId IS NOT NULL;

    UPDATE a
    SET Status = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN fa.AssetValueChangeLine AS l ON l.ComponentAssetId = a.Id AND l.AssetValueChangeId = @Id;

    DELETE FROM fa.AssetPlacement WHERE SourceDocumentType = 'FixedAssets.AssetValueChange' AND SourceDocumentId = @Id;

    UPDATE a
    SET Status = x.PriorAssetStatus, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    CROSS APPLY (SELECT TOP (1) l.PriorAssetStatus FROM fa.AssetValueChangeLine AS l
                 WHERE l.AssetValueChangeId = @Id AND l.AssetId = a.Id AND l.PriorAssetStatus IS NOT NULL ORDER BY l.LineNumber) AS x
    WHERE a.Status <> x.PriorAssetStatus;

    UPDATE fa.AssetValueChange
    SET Status = 8, ReversalDate = @ReversalDate, ReversalReason = @Reason, ReversedAt = SYSUTCDATETIME(), ReversedBy = @UserId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT RowVersion FROM fa.AssetValueChange WHERE Id = @Id;
END;
