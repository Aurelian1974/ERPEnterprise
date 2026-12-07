CREATE OR ALTER PROCEDURE sales.usp_Return_Save
    @CompanyId  int,
    @Header     nvarchar(max),
    @Lines      nvarchar(max),
    @Lots       nvarchar(max),
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Returul de la client in ciorna sau autorizat (02.03, V6 3.1), rescris integral: antetul, liniile si loturile calculate de aplicatie. Avizul sursa e al
    -- firmei si al clientului, validat si nestornat (52700); linia e a avizului, o singura data pe retur; cantitatea nu trece de ce a ramas nestornat si
    -- nereturnat pe linia avizului (52701, verificat sub blocarea avizului; grupul RETURN din Nucleu limiteaza si el, 50045); lotul e unul livrat pe linia
    -- sursa si nu se returneaza peste ce a iesit din el (52705). Ambalajele SGR (RC-SGR, comportamentul Return.Deposit, V6 3.7): liniile sunt articole de
    -- garantie (Item.DepositItemId al altui articol, 52018) si, pe fiecare, ce s-a returnat in fereastra SgrReturnLookbackDays nu trece de ambalajele
    -- livrate clientului in aceeasi fereastra (52740): liniile avizelor validate (stornarile au cantitate negativa) ale articolelor cu acel ambalaj, minus
    -- marfa plina returnata din aviz. Verificarea e serializata pe client (sp_getapplock). Returul receptionat nu se mai modifica (52710). Lipsa (52020);
    -- versiune diferita (52017).
    -- Intoarce antetul (Id, RowVersion), liniile (LineNo, Id) si loturile (Id, LineId, DeliveryNoteLotId).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Id bigint = JSON_VALUE(@Header, '$.Id'), @NoteId bigint = JSON_VALUE(@Header, '$.DeliveryNoteId'),
        @PartnerId int = JSON_VALUE(@Header, '$.PartnerId'), @ReasonId int = JSON_VALUE(@Header, '$.ReasonId'),
        @Prefix nvarchar(20) = JSON_VALUE(@Header, '$.Prefix'), @Year smallint = JSON_VALUE(@Header, '$.Year');

    BEGIN TRANSACTION;

    IF @Id IS NOT NULL
    BEGIN
        DECLARE @Status tinyint, @Current binary(8);
        SELECT @Status = [Status], @Current = RowVersion FROM sales.CustomerReturn WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 52020, N'Returul nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Returul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
        IF @Status NOT IN (1, 2)
            THROW 52710, N'Returul recepționat nu se mai modifică.', 1;
    END;

    IF NOT EXISTS (SELECT 1 FROM sales.ReasonCode WHERE Id = @ReasonId AND Kind = 3)
        THROW 52018, N'Motivul returului nu există.', 1;

    IF @NoteId IS NOT NULL
    BEGIN
        DECLARE @NoteStatus tinyint, @NotePartner int, @IsReversal bit;
        SELECT @NoteStatus = [Status], @NotePartner = PartnerId, @IsReversal = IsReversal
        FROM sales.SalesDeliveryNote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @NoteId AND CompanyId = @CompanyId;
        IF @NoteStatus IS NULL OR @IsReversal = 1 OR @NoteStatus NOT IN (3, 4, 6, 7) OR @NotePartner <> @PartnerId
            THROW 52700, N'Avizul sursă nu este validat, este stornat sau este al altui client.', 1;
    END;

    IF @Id IS NULL
    BEGIN
        DECLARE @SeriesId int = (SELECT TOP (1) s.Id FROM core.NumberSeries AS s JOIN core.DocumentType AS dt ON dt.Id = s.DocumentTypeId
                                 WHERE s.CompanyId = @CompanyId AND dt.Code = N'Sales.CustomerReturn' AND s.PrefixKey = UPPER(@Prefix) AND s.[Year] = @Year
                                 ORDER BY s.IsDefault DESC, s.Id);
        INSERT INTO sales.CustomerReturn (CompanyId, TransactionTypeId, NumberSeriesId, Number, DocDate, PartnerId, DeliveryPointId, DeliveryNoteId, CustomerDocRef,
            CustomerDocDate, WarehouseId, TargetWarehouseId, DepotId, ReasonId, ReasonNote, ComplaintRef, RequiresPickup, ReturnPolicyId, PolicyOverride,
            CurrencyCode, QualityCheck, Notes, CreatedBy)
        SELECT @CompanyId, h.TransactionTypeId, @SeriesId, h.Number, h.DocDate, h.PartnerId, h.DeliveryPointId, h.DeliveryNoteId, h.CustomerDocRef,
            h.CustomerDocDate, h.WarehouseId, h.TargetWarehouseId, h.DepotId, h.ReasonId, h.ReasonNote, h.ComplaintRef, ISNULL(h.RequiresPickup, 0),
            h.ReturnPolicyId, ISNULL(h.PolicyOverride, 0), h.CurrencyCode, ISNULL(h.QualityCheck, 1), h.Notes, @UserId
        FROM OPENJSON(@Header) WITH (TransactionTypeId int, Number nvarchar(30), DocDate date, PartnerId int, DeliveryPointId int, DeliveryNoteId bigint,
            CustomerDocRef nvarchar(50), CustomerDocDate date, WarehouseId int, TargetWarehouseId int, DepotId int, ReasonId int, ReasonNote nvarchar(500),
            ComplaintRef nvarchar(50), RequiresPickup bit, ReturnPolicyId int, PolicyOverride bit, CurrencyCode char(3), QualityCheck bit,
            Notes nvarchar(1000)) AS h;
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE r SET DocDate = h.DocDate, DeliveryPointId = h.DeliveryPointId, CustomerDocRef = h.CustomerDocRef, CustomerDocDate = h.CustomerDocDate,
            WarehouseId = h.WarehouseId, TargetWarehouseId = h.TargetWarehouseId, DepotId = h.DepotId, ReasonId = h.ReasonId, ReasonNote = h.ReasonNote,
            ComplaintRef = h.ComplaintRef, RequiresPickup = ISNULL(h.RequiresPickup, 0), ReturnPolicyId = h.ReturnPolicyId,
            PolicyOverride = ISNULL(h.PolicyOverride, 0), QualityCheck = ISNULL(h.QualityCheck, 1), Notes = h.Notes, ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        FROM sales.CustomerReturn AS r
        CROSS JOIN OPENJSON(@Header) WITH (DocDate date, DeliveryPointId int, CustomerDocRef nvarchar(50), CustomerDocDate date, WarehouseId int,
            TargetWarehouseId int, DepotId int, ReasonId int, ReasonNote nvarchar(500), ComplaintRef nvarchar(50), RequiresPickup bit, ReturnPolicyId int,
            PolicyOverride bit, QualityCheck bit, Notes nvarchar(1000)) AS h
        WHERE r.Id = @Id;
        DELETE FROM sales.CustomerReturnLine WHERE ReturnId = @Id;
    END;

    INSERT INTO sales.CustomerReturnLine (ReturnId, [LineNo], DeliveryNoteLineId, ItemVariantId, UomId, QtyAnnounced, ReasonId, UnitPrice, DiscountPct, VatRateId,
        VatPercent, UnitCostRon)
    SELECT @Id, j.[LineNo], j.DeliveryNoteLineId, j.ItemVariantId, j.UomId, j.QtyAnnounced, j.ReasonId, j.UnitPrice, ISNULL(j.DiscountPct, 0), j.VatRateId,
        j.VatPercent, j.UnitCostRon
    FROM OPENJSON(@Lines) WITH ([LineNo] smallint, DeliveryNoteLineId bigint, ItemVariantId int, UomId int, QtyAnnounced decimal(19,6), ReasonId int,
        UnitPrice decimal(19,6), DiscountPct decimal(9,4), VatRateId int, VatPercent decimal(9,4), UnitCostRon decimal(19,6)) AS j;

    INSERT INTO sales.CustomerReturnLot (LineId, DeliveryNoteLotId, LotId, SerialId, QtyBase, UnitCostRon)
    SELECT l.Id, j.DeliveryNoteLotId, j.LotId, j.SerialId, j.QtyBase, j.UnitCostRon
    FROM OPENJSON(@Lots) WITH ([LineNo] smallint, DeliveryNoteLotId bigint, LotId int, SerialId int, QtyBase decimal(19,6), UnitCostRon decimal(19,6)) AS j
    JOIN sales.CustomerReturnLine AS l ON l.ReturnId = @Id AND l.[LineNo] = j.[LineNo];

    IF EXISTS (SELECT 1 FROM sales.CustomerReturnLine AS l WHERE l.ReturnId = @Id AND l.ReasonId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM sales.ReasonCode AS r WHERE r.Id = l.ReasonId AND r.Kind = 3))
        THROW 52018, N'Motivul unei linii nu este un motiv de retur.', 1;

    -- Liniile cu sursa sunt ale avizului returului, cu articolul liniei de aviz, fiecare o singura data.
    IF EXISTS (SELECT 1 FROM sales.CustomerReturnLine AS l
               LEFT JOIN sales.SalesDeliveryNoteLine AS dl ON dl.Id = l.DeliveryNoteLineId
               WHERE l.ReturnId = @Id AND ((@NoteId IS NULL AND l.DeliveryNoteLineId IS NOT NULL) OR (@NoteId IS NOT NULL AND l.DeliveryNoteLineId IS NULL)
                     OR (l.DeliveryNoteLineId IS NOT NULL AND (dl.Id IS NULL OR dl.DeliveryNoteId <> @NoteId OR dl.ItemVariantId <> l.ItemVariantId))))
        THROW 52700, N'O linie a returului nu este a avizului sursă.', 1;
    IF EXISTS (SELECT 1 FROM sales.CustomerReturnLine WHERE ReturnId = @Id AND DeliveryNoteLineId IS NOT NULL GROUP BY DeliveryNoteLineId HAVING COUNT(*) > 1)
        THROW 52018, N'O linie de aviz apare o singură dată pe retur.', 1;

    IF @NoteId IS NOT NULL
    BEGIN
        IF EXISTS (SELECT 1 FROM sales.CustomerReturnLot AS t JOIN sales.CustomerReturnLine AS l ON l.Id = t.LineId
                   LEFT JOIN sales.SalesDeliveryNoteLot AS nt ON nt.Id = t.DeliveryNoteLotId
                   WHERE l.ReturnId = @Id AND (nt.Id IS NULL OR nt.LineId <> l.DeliveryNoteLineId OR ISNULL(nt.LotId, 0) <> ISNULL(t.LotId, 0)
                         OR ISNULL(nt.SerialId, 0) <> ISNULL(t.SerialId, 0)))
            THROW 52705, N'Lotul returnat nu a fost livrat pe linia avizului sursă.', 1;
        IF EXISTS (SELECT 1 FROM sales.CustomerReturnLine AS l WHERE l.ReturnId = @Id
                   AND l.QtyAnnounced <> ISNULL((SELECT SUM(t.QtyBase) FROM sales.CustomerReturnLot AS t WHERE t.LineId = l.Id), 0))
            THROW 52705, N'Loturile liniei nu acoperă cantitatea returnată.', 1;

        IF EXISTS (SELECT 1 FROM sales.SalesDeliveryNoteLot AS nt
                   WHERE nt.Id IN (SELECT t.DeliveryNoteLotId FROM sales.CustomerReturnLot AS t JOIN sales.CustomerReturnLine AS l ON l.Id = t.LineId WHERE l.ReturnId = @Id)
                     AND nt.QtyBase
                         - ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLot AS x JOIN sales.SalesDeliveryNoteLine AS xl ON xl.Id = x.LineId
                                   JOIN sales.SalesDeliveryNote AS xd ON xd.Id = xl.DeliveryNoteId WHERE x.ReversalOfLotId = nt.Id AND xd.[Status] IN (1, 3)), 0)
                         - (SELECT SUM(t.QtyBase) FROM sales.CustomerReturnLot AS t JOIN sales.CustomerReturnLine AS l ON l.Id = t.LineId
                            JOIN sales.CustomerReturn AS r ON r.Id = l.ReturnId WHERE t.DeliveryNoteLotId = nt.Id AND r.[Status] <> 9) < 0)
            THROW 52705, N'Din lotul returnat nu a rămas atât de returnat pe avizul sursă.', 1;

        IF EXISTS (SELECT 1 FROM sales.SalesDeliveryNoteLine AS dl
                   WHERE dl.DeliveryNoteId = @NoteId
                     AND dl.QtyBase
                         - ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLine AS x JOIN sales.SalesDeliveryNote AS xd ON xd.Id = x.DeliveryNoteId
                                   WHERE x.ReversalOfLineId = dl.Id AND xd.[Status] IN (1, 3)), 0)
                         - ISNULL((SELECT SUM(CASE WHEN r.[Status] IN (1, 2) THEN l.QtyAnnounced ELSE l.QtyReceived END)
                                   FROM sales.CustomerReturnLine AS l JOIN sales.CustomerReturn AS r ON r.Id = l.ReturnId
                                   WHERE l.DeliveryNoteLineId = dl.Id AND r.[Status] <> 9), 0) < 0)
            THROW 52701, N'Cantitatea returnată depășește ce a rămas de returnat pe linia avizului.', 1;
    END;

    IF EXISTS (SELECT 1 FROM sales.CustomerReturn AS r JOIN core.TransactionType AS tt ON tt.Id = r.TransactionTypeId
               WHERE r.Id = @Id AND tt.Behavior = 'Return.Deposit')
    BEGIN
        IF @NoteId IS NOT NULL OR EXISTS (SELECT 1 FROM sales.CustomerReturnLine AS l JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
                                          WHERE l.ReturnId = @Id AND NOT EXISTS (SELECT 1 FROM core.Item AS i WHERE i.DepositItemId = v.ItemId))
            THROW 52018, N'Returul SGR are doar ambalaje cu garanție, fără aviz sursă.', 1;

        DECLARE @Resource nvarchar(255) = CONCAT(N'sales.sgr.', @CompanyId, N'.', @PartnerId), @Lock int;
        EXEC @Lock = sp_getapplock @Resource = @Resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
        IF @Lock < 0
            THROW 52017, N'Alt retur SGR al clientului se salvează acum; reîncercați.', 1;

        DECLARE @DocDate date = (SELECT DocDate FROM sales.CustomerReturn WHERE Id = @Id);
        DECLARE @From date = DATEADD(DAY, -ISNULL((SELECT SgrReturnLookbackDays FROM sales.SalesSettings WHERE CompanyId = @CompanyId), 365), @DocDate);

        DECLARE @Packages TABLE (ItemId int PRIMARY KEY);
        INSERT INTO @Packages (ItemId)
        SELECT DISTINCT v.ItemId FROM sales.CustomerReturnLine AS l JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId WHERE l.ReturnId = @Id;

        IF EXISTS (
            SELECT 1
            FROM @Packages AS p
            CROSS APPLY (SELECT ISNULL(SUM(dl.QtyBase), 0) AS Qty
                         FROM sales.SalesDeliveryNoteLine AS dl
                         JOIN sales.SalesDeliveryNote AS d ON d.Id = dl.DeliveryNoteId
                         JOIN core.ItemVariant AS v ON v.Id = dl.ItemVariantId
                         JOIN core.Item AS i ON i.Id = v.ItemId
                         WHERE d.CompanyId = @CompanyId AND d.PartnerId = @PartnerId AND d.[Status] IN (3, 4, 6, 7)
                           AND d.DocDate BETWEEN @From AND @DocDate AND i.DepositItemId = p.ItemId) AS delivered
            CROSS APPLY (SELECT ISNULL(SUM(CASE WHEN r.[Status] IN (1, 2) THEN l.QtyAnnounced ELSE l.QtyReceived END), 0) AS Qty
                         FROM sales.CustomerReturnLine AS l
                         JOIN sales.CustomerReturn AS r ON r.Id = l.ReturnId
                         JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
                         JOIN core.Item AS i ON i.Id = v.ItemId
                         WHERE r.CompanyId = @CompanyId AND r.PartnerId = @PartnerId AND r.[Status] <> 9 AND r.DeliveryNoteId IS NOT NULL
                           AND r.DocDate BETWEEN @From AND @DocDate AND i.DepositItemId = p.ItemId) AS full_returned
            CROSS APPLY (SELECT ISNULL(SUM(CASE WHEN r.[Status] IN (1, 2) THEN l.QtyAnnounced ELSE l.QtyReceived END), 0) AS Qty
                         FROM sales.CustomerReturnLine AS l
                         JOIN sales.CustomerReturn AS r ON r.Id = l.ReturnId
                         JOIN core.TransactionType AS tt ON tt.Id = r.TransactionTypeId
                         JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
                         WHERE r.CompanyId = @CompanyId AND r.PartnerId = @PartnerId AND r.[Status] <> 9 AND tt.Behavior = 'Return.Deposit'
                           AND r.DocDate BETWEEN @From AND @DocDate AND v.ItemId = p.ItemId) AS packages
            WHERE packages.Qty > delivered.Qty - full_returned.Qty)
            THROW 52740, N'Ambalajele SGR returnate depășesc ambalajele livrate clientului în fereastra de verificare.', 1;
    END;

    COMMIT;
    SELECT Id, RowVersion FROM sales.CustomerReturn WHERE Id = @Id;
    SELECT [LineNo], Id FROM sales.CustomerReturnLine WHERE ReturnId = @Id;
    SELECT t.Id, t.LineId, t.DeliveryNoteLotId FROM sales.CustomerReturnLot AS t JOIN sales.CustomerReturnLine AS l ON l.Id = t.LineId WHERE l.ReturnId = @Id;
END;
