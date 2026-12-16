CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_Confirm
    @CompanyId       int,
    @Id              bigint,
    @DeliveredAt     datetime2(0),
    @ReceivedByName  nvarchar(100) = NULL,
    @PodAttachmentId int = NULL,
    @Lines           nvarchar(max),
    @RowVersion      binary(8),
    @UserId          int
AS
BEGIN
    -- Confirmarea livrarii (02.03, V4 3.8, ecranul v4-07): data si ora, cine a primit, avizul semnat scanat si, pe linii, cantitatea primita (lipsa = toata).
    -- Doar un aviz validat sau plecat, nestornat (52360); primit peste livrat (52363); diferenta cere motiv de tip 8 (52353). Avizul trece in Livrat.
    -- Atasamentul e al firmei (52018).
    -- @Lines: [{LineId, ReceivedQtyBase, ReasonId}]. Intoarce RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8), @IsReversal bit;
    SELECT @Status = [Status], @Current = RowVersion, @IsReversal = IsReversal
    FROM sales.SalesDeliveryNote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Avizul nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Avizul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @IsReversal = 1 OR @Status NOT IN (3, 6)
        THROW 52360, N'Se confirmă doar un aviz validat sau plecat, nestornat.', 1;
    -- Referintele sunt ale firmei curente (SP-25; R115).
    IF @PodAttachmentId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Attachment WHERE Id = @PodAttachmentId AND CompanyId = @CompanyId)
        THROW 52018, N'Avizul semnat atașat nu există în firmă.', 1;

    DECLARE @L TABLE (LineId bigint PRIMARY KEY, ReceivedQtyBase decimal(19,6), ReasonId int);
    INSERT INTO @L SELECT LineId, ReceivedQtyBase, ReasonId FROM OPENJSON(@Lines) WITH (LineId bigint, ReceivedQtyBase decimal(19,6), ReasonId int);
    IF EXISTS (SELECT 1 FROM @L AS x WHERE NOT EXISTS (SELECT 1 FROM sales.SalesDeliveryNoteLine AS l WHERE l.Id = x.LineId AND l.DeliveryNoteId = @Id))
        THROW 52018, N'O linie confirmată nu este a avizului.', 1;
    IF EXISTS (SELECT 1 FROM @L AS x JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = x.LineId WHERE x.ReceivedQtyBase < 0 OR x.ReceivedQtyBase > l.QtyBase)
        THROW 52363, N'Cantitatea primită de client nu poate depăși cantitatea livrată.', 1;
    IF EXISTS (SELECT 1 FROM @L AS x JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = x.LineId
               WHERE x.ReceivedQtyBase < l.QtyBase
                 AND NOT EXISTS (SELECT 1 FROM sales.ReasonCode AS r WHERE r.Id = x.ReasonId AND r.Kind = 8 AND r.IsActive = 1))
        THROW 52353, N'Diferența la livrare cere un motiv de tip „diferență la pregătire sau la livrare”.', 1;

    UPDATE l SET ReceivedQtyBase = ISNULL(x.ReceivedQtyBase, l.QtyBase),
        ReceiveDifferenceReasonId = CASE WHEN ISNULL(x.ReceivedQtyBase, l.QtyBase) < l.QtyBase THEN x.ReasonId END
    FROM sales.SalesDeliveryNoteLine AS l LEFT JOIN @L AS x ON x.LineId = l.Id
    WHERE l.DeliveryNoteId = @Id;

    UPDATE sales.SalesDeliveryNote SET [Status] = 7, DeliveredAt = @DeliveredAt, ReceivedByName = @ReceivedByName, PodAttachmentId = @PodAttachmentId,
        ConfirmedAt = SYSUTCDATETIME(), ConfirmedBy = @UserId, DispatchAt = ISNULL(DispatchAt, @DeliveredAt), ModifiedAt = SYSUTCDATETIME(),
        ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;
    SELECT RowVersion FROM sales.SalesDeliveryNote WHERE Id = @Id;
END;
