CREATE OR ALTER PROCEDURE sales.usp_Quote_Revise
    @CompanyId  int,
    @Id         bigint,
    @Reason     nvarchar(500),
    @Header     nvarchar(max),
    @Lines      nvarchar(max),
    @Today      date,
    @RowVersion binary(8) = NULL,
    @RequiredLevel tinyint = NULL,
    @ExtraDays  smallint = 0,
    @UserId     int
AS
BEGIN
    -- Revizia ofertei (V3 3.7, 4.2–4.3): din Trimisa, din Pierduta inca valabila sau din Expirata cu o valabilitate noua de azi incolo (altfel 52201,
    -- 52200). Instantaneul versiunii inlocuite (antet, linii, livrari) intra in SalesDocumentRevision, apoi continutul nou, Revision + 1 si starea Aprobata,
    -- de unde aplicatia o retrimite; cu un nivel cerut (valoarea peste cea aprobata plus toleranta, V3 3.8), De aprobat si revizia marcata RequiredReapproval. Fara motiv: 52223. Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NULLIF(LTRIM(RTRIM(@Reason)), N'') IS NULL
        THROW 52223, N'Revizia cere un motiv.', 1;

    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8), @Valid date, @Revision smallint, @NetBefore decimal(19,4);
    SELECT @Status = [Status], @Current = RowVersion, @Valid = ValidUntil, @Revision = Revision, @NetBefore = NetAmountRon
    FROM sales.SalesQuote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Oferta nu există în firmă.', 1;
    IF @RowVersion IS NOT NULL AND @Current <> @RowVersion
        THROW 52017, N'Oferta a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (6, 10, 11)
        THROW 52201, N'Se revizuiește o ofertă trimisă, pierdută sau expirată; ciorna și oferta aprobată se modifică direct.', 1;
    IF @Status = 10 AND @Valid < @Today
        THROW 52200, N'Oferta pierdută a expirat; nu se mai revizuiește.', 1;

    DECLARE @NewValid date = JSON_VALUE(@Header, '$.ValidUntil');
    IF @NewValid IS NULL OR @NewValid < @Today
        THROW 52200, N'Valabilitatea reviziei trebuie să fie de azi încolo.', 1;

    DECLARE @Snapshot nvarchar(max) = (
        SELECT q.Number, q.Revision, q.DocDate, q.PartnerId, q.ContactId, q.QuoteEmail, q.DeliveryPointId, q.SalesAgentId, q.CurrencyCode, q.PriceListId,
               q.PriceDate, q.PaymentTermDays, q.PaymentMethodId, q.ShippingMethodId, q.Incoterm, q.IncotermPlace, q.WarehouseId, q.RequestedDate, q.ValidUntil,
               q.TentativeReserve, q.[Status], q.ListAmount, q.DiscountAmount, q.NetAmount, q.VatAmount, q.TotalAmount, q.NetAmountRon, q.MaxNetAmount,
               q.MaxNetAmountRon, q.NoteToCustomer,
               (SELECT l.Id, l.[LineNo], l.LineKind, l.ItemVariantId, l.UomId, l.Qty, l.QtyBase, l.[Description], l.AlternativeGroup, l.IsPrincipal, l.IsOptional,
                       l.ListPrice, l.UnitPrice, l.ManualDiscountPct, l.IsPriceOverridden, l.VatRateId, l.VatPercent, l.NetAmount, l.VatAmount, l.LeadTimeText,
                       (SELECT s.Seq, s.RequestedDate, s.Qty FROM sales.SalesQuoteSchedule AS s WHERE s.LineId = l.Id ORDER BY s.Seq FOR JSON PATH) AS Schedules
                FROM sales.SalesQuoteLine AS l WHERE l.QuoteId = q.Id ORDER BY l.[LineNo] FOR JSON PATH) AS Lines
        FROM sales.SalesQuote AS q WHERE q.Id = @Id
        FOR JSON PATH, WITHOUT_ARRAY_WRAPPER, INCLUDE_NULL_VALUES);

    EXEC sales.usp_Quote_ApplyVersion @Id = @Id, @Header = @Header, @Lines = @Lines, @UserId = @UserId;

    DECLARE @NetAfter decimal(19,4) = (SELECT NetAmountRon FROM sales.SalesQuote WHERE Id = @Id);
    INSERT INTO sales.SalesDocumentRevision (CompanyId, DocumentType, DocumentId, Revision, ChangedBy, Reason, SnapshotJson, NetAmountRonBefore, NetAmountRonAfter,
        RequiredReapproval)
    VALUES (@CompanyId, 1, @Id, @Revision + 1, @UserId, LTRIM(RTRIM(@Reason)), @Snapshot, @NetBefore, @NetAfter, CASE WHEN @RequiredLevel IS NULL THEN 0 ELSE 1 END);

    UPDATE sales.SalesQuoteLine SET IsAccepted = NULL, AcceptedQty = NULL WHERE QuoteId = @Id AND IsAccepted IS NOT NULL;
    UPDATE sales.SalesQuote SET Revision = @Revision + 1, AcceptedAt = NULL, AcceptedByContact = NULL, AcceptanceRef = NULL, AcceptanceRecordedBy = NULL, [Status] = 5, ApprovedAt = SYSUTCDATETIME(), ApprovedBy = @UserId, ApprovedNetAmountRon = CASE WHEN @RequiredLevel IS NULL THEN MaxNetAmountRon ELSE ApprovedNetAmountRon END,
        LostAt = NULL, LostReasonId = NULL, CompetitorName = NULL, CompetitorPriceNote = NULL, ExpiredAt = NULL
    WHERE Id = @Id;
    IF @RequiredLevel IS NOT NULL
        EXEC sales.usp_SalesApproval_Request @CompanyId = @CompanyId, @DocumentType = 1, @Id = @Id, @Level = @RequiredLevel, @ExtraDays = @ExtraDays, @UserId = @UserId;
    COMMIT;
    SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesQuote WHERE Id = @Id;
END;
