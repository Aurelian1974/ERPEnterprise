CREATE OR ALTER PROCEDURE fa.usp_AssetRestructure_Reverse
    @CompanyId     int,
    @UserId        int,
    @Id            bigint,
    @RowVersion    binary(8),
    @ReversalDate  date,
    @Reason        nvarchar(500)
AS
BEGIN
    -- Stornarea compunerii sau descompunerii (02.15 M4 2 regula 3), in tranzactia aplicatiei (SP-03), numai daca e ultima operatie pe sursele si
    -- fisele rezultate (65490). Jurnalul documentului se anuleaza cu semn opus, fisele noi trec in starea 9 (numerele nu se refolosesc), locul lor se
    -- sterge, iar sursele revin in starea dinainte. Intoarce efectul (randurile anulate), apoi RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Date date, @ValidatedAt datetime2(3), @Month date;
    SELECT @Status = Status, @Current = RowVersion, @Date = DocumentDate, @ValidatedAt = ValidatedAt, @Month = EffectiveMonth
    FROM fa.AssetRestructure WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Documentul de compunere sau descompunere nu există în firma curentă.', 1;
    IF @Status <> 3
        THROW 65405, N'Se stornează numai un document validat.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Documentul a fost modificat între timp de alt utilizator; reîncărcați-l.', 1;
    IF @ReversalDate < @Date
        THROW 65406, N'Data stornării nu poate fi înaintea datei documentului.', 1;

    DECLARE @Assets fa.AssetIdList;
    INSERT INTO @Assets (Id)
    SELECT AssetId FROM fa.AssetRestructureSource WHERE AssetRestructureId = @Id
    UNION
    SELECT AssetId FROM fa.AssetRestructureTarget WHERE AssetRestructureId = @Id AND AssetId IS NOT NULL;

    EXEC fa.usp_AssetOperation_Check @Assets = @Assets, @EffectiveDate = @Month, @DocumentType = 'FixedAssets.AssetRestructure', @DocumentId = @Id,
        @ValidatedAt = @ValidatedAt;

    IF EXISTS (SELECT 1 FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK)
               JOIN fa.AssetRestructureTarget AS t ON t.AssetId = a.Id AND t.AssetRestructureId = @Id AND t.KeepsSource = 0
               WHERE a.Status NOT IN (2, 4) AND NOT (a.Status = 1 AND a.CommissioningDate IS NULL))
        -- Compunerea fiselor nepuse in functiune (raspunsul 10): dupa PIF-ul tintei nu se mai storneaza.
        OR EXISTS (SELECT 1 FROM fa.AssetRestructureSource AS s
                   JOIN fa.AssetRestructureTarget AS t ON t.AssetRestructureId = s.AssetRestructureId AND t.KeepsSource = 0
                   JOIN fa.Asset AS a ON a.Id = t.AssetId
                   WHERE s.AssetRestructureId = @Id AND s.PriorAssetStatus = 1 AND a.Status <> 1)
        THROW 65401, N'O fișă rezultată nu mai este în funcțiune (sau a fost pusă în funcțiune după compunere); documentul nu se mai stornează.', 1;

    EXEC fa.usp_AssetRestructure_Effects @CompanyId = @CompanyId, @Id = @Id;

    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DepreciationDelta, ImpairmentDelta, ReserveDelta, UnitsDelta,
        MonthsDelta, DocumentType, DocumentId, DocumentLineId, CreatedBy)
    SELECT g.AssetId, g.BookCode, g.PeriodDate, g.MovementType, -g.GrossDelta, -g.DepreciationDelta, -g.ImpairmentDelta, -g.ReserveDelta, -g.UnitsDelta,
           -g.MonthsDelta, g.DocumentType, g.DocumentId, g.DocumentLineId, @UserId
    FROM fa.AssetLedger AS g
    WHERE g.DocumentType = 'FixedAssets.AssetRestructure' AND g.DocumentId = @Id;

    -- Fisele noi trec in starea 9; tinta existenta (raspunsul 10) ramane, cu durata regimurilor de dinainte.
    UPDATE a SET Status = 9, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN fa.AssetRestructureTarget AS t ON t.AssetId = a.Id AND t.AssetRestructureId = @Id AND t.KeepsSource = 0
    JOIN fa.AssetRestructure AS r ON r.Id = t.AssetRestructureId
    WHERE r.TargetAssetId IS NULL OR r.TargetAssetId <> a.Id;

    UPDATE b SET UsefulLifeMonths = x.PriorUsefulLifeMonths, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.AssetBook AS b
    JOIN fa.AssetRestructureTargetBook AS x ON x.AssetRestructureId = @Id AND x.AssetId = b.AssetId AND x.BookCode = b.BookCode;

    DELETE FROM fa.AssetPlacement WHERE SourceDocumentType = 'FixedAssets.AssetRestructure' AND SourceDocumentId = @Id;

    UPDATE a SET Status = s.PriorAssetStatus, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN fa.AssetRestructureSource AS s ON s.AssetId = a.Id AND s.AssetRestructureId = @Id
    WHERE s.PriorAssetStatus IS NOT NULL AND a.Status <> s.PriorAssetStatus;

    UPDATE fa.AssetRestructure
    SET Status = 8, ReversalDate = @ReversalDate, ReversalReason = @Reason, ReversedAt = SYSUTCDATETIME(), ReversedBy = @UserId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    SELECT RowVersion FROM fa.AssetRestructure WHERE Id = @Id;
END;
