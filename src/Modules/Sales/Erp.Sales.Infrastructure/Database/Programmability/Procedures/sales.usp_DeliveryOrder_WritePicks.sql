CREATE OR ALTER PROCEDURE sales.usp_DeliveryOrder_WritePicks
    @CompanyId  int,
    @Id         bigint,
    @Lines      nvarchar(max),
    @Picks      nvarchar(max),
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Alegerile pe loturi ale liniilor date (02.03, V4 3.1): propunerea FEFO de la lansare sau cantitatile pregatite (cu lotul schimbat, motivul alegerii
    -- altui lot, S4). @Lines: [{LineId, DifferenceReasonId}] = liniile ale caror alegeri se rescriu; @Picks: [{LineId, LotId, SerialId, LotCode, ExpiryDate,
    -- QtyProposed, QtyPicked, LotOverrideReason}]. Pregatitul liniei = suma alegerilor pregatite; peste cerut, 52352. Doar in Lansata sau In pregatire (52351).
    -- Alegerile vechi ale liniilor se sterg, deci versiunea citita de cel care salveaza se verifica sub blocare (52017); NULL = propunerea de la lansare,
    -- care nu inlocuieste nimic scris. Lipsa (52020). Starile: 3 = Lansata, 5 = In pregatire. Motivul diferentei e
    -- de felul 8 (ReasonCode.Kind) = diferenta la pregatire sau la livrare (52353). Intoarce toate alegerile dispozitiei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.DeliveryOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Dispoziția de livrare nu există în firmă.', 1;
    IF @RowVersion IS NOT NULL AND @Current <> @RowVersion
        THROW 52017, N'Dispoziția a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (3, 5)
        THROW 52351, N'Cantitățile se înregistrează pe o dispoziție lansată sau în pregătire.', 1;

    DECLARE @L TABLE (LineId bigint PRIMARY KEY, DifferenceReasonId int);
    INSERT INTO @L SELECT LineId, DifferenceReasonId FROM OPENJSON(@Lines) WITH (LineId bigint, DifferenceReasonId int);
    IF EXISTS (SELECT 1 FROM @L AS x WHERE NOT EXISTS (SELECT 1 FROM sales.DeliveryOrderLine AS l WHERE l.Id = x.LineId AND l.DeliveryOrderId = @Id))
       OR EXISTS (SELECT 1 FROM OPENJSON(@Picks) WITH (LineId bigint) AS p WHERE p.LineId NOT IN (SELECT LineId FROM @L))
        THROW 52018, N'O alegere nu este a unei linii a dispoziției.', 1;
    IF EXISTS (SELECT 1 FROM @L AS x WHERE x.DifferenceReasonId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM sales.ReasonCode AS r WHERE r.Id = x.DifferenceReasonId AND r.Kind = 8 AND r.IsActive = 1))
        THROW 52353, N'Diferența de pregătire cere un motiv de tip „diferență la pregătire sau la livrare”.', 1;

    DELETE k FROM sales.DeliveryOrderPick AS k JOIN @L AS x ON x.LineId = k.LineId;
    INSERT INTO sales.DeliveryOrderPick (LineId, LotId, SerialId, LotCode, ExpiryDate, QtyProposed, QtyPicked, LotOverrideReason, PickedBy, PickedAt)
    SELECT p.LineId, p.LotId, p.SerialId, p.LotCode, p.ExpiryDate, ISNULL(p.QtyProposed, 0), p.QtyPicked, p.LotOverrideReason,
        CASE WHEN p.QtyPicked IS NOT NULL THEN @UserId END, CASE WHEN p.QtyPicked IS NOT NULL THEN SYSUTCDATETIME() END
    FROM OPENJSON(@Picks) WITH (LineId bigint, LotId int, SerialId int, LotCode nvarchar(50), ExpiryDate date, QtyProposed decimal(19,6),
        QtyPicked decimal(19,6), LotOverrideReason tinyint) AS p
    WHERE ISNULL(p.QtyProposed, 0) > 0 OR ISNULL(p.QtyPicked, 0) > 0;

    IF EXISTS (SELECT 1 FROM sales.DeliveryOrderLine AS l JOIN @L AS x ON x.LineId = l.Id
               WHERE ISNULL((SELECT SUM(ISNULL(k.QtyPicked, 0)) FROM sales.DeliveryOrderPick AS k WHERE k.LineId = l.Id), 0) > l.QtyRequested)
        THROW 52352, N'Cantitatea pregătită depășește cantitatea cerută pe linie.', 1;

    UPDATE l SET QtyPicked = ISNULL((SELECT SUM(ISNULL(k.QtyPicked, 0)) FROM sales.DeliveryOrderPick AS k WHERE k.LineId = l.Id), 0),
        DifferenceReasonId = x.DifferenceReasonId
    FROM sales.DeliveryOrderLine AS l JOIN @L AS x ON x.LineId = l.Id;

    UPDATE sales.DeliveryOrder SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    COMMIT;

    SELECT k.Id, k.LineId, k.LotId, k.SerialId, k.LotCode, k.ExpiryDate, k.QtyProposed, k.QtyPicked
    FROM sales.DeliveryOrderPick AS k JOIN sales.DeliveryOrderLine AS l ON l.Id = k.LineId
    WHERE l.DeliveryOrderId = @Id
    ORDER BY l.[LineNo], k.Id;
END;
