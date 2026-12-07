CREATE OR ALTER PROCEDURE sales.usp_Return_Receive
    @CompanyId  int,
    @Id         bigint,
    @Lines      nvarchar(max),
    @Lots       nvarchar(max),
    @Today      date,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Receptia returului (02.03, V6 3.2 pasii 1 si 4), in tranzactia comenzii aplicatiei; miscarea de stoc o face aplicatia prin IStockLedger. Cantitatea
    -- primita pe linie (@Lines: LineId, QtyReceived; lipsa = cea anuntata) nu trece de cea anuntata (52701), iar loturile primite (@Lots: Id, QtyBase) o
    -- acopera exact (52705). Autorizarea expirata opreste receptia (52706). Partea acoperita din restul nefacturat al avizului (V6 regula 6: intai partea
    -- nefacturata) devine UninvoicedQty si scade restul de facturat; restul primit e cantitatea de creditat. Avizul ramas fara rest de facturat trece in
    -- Inchis. Returul de ambalaje SGR (Return.Deposit) nu are aviz: tot ce s-a primit se crediteaza (garantia, V6 3.7). Doar returul in ciorna sau
    -- autorizat (52710). Lipsa (52020); versiune diferita (52017). Intoarce versiunea si liniile.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8), @NoteId bigint, @ValidUntil date;
    SELECT @Status = [Status], @Current = RowVersion, @NoteId = DeliveryNoteId, @ValidUntil = ApprovalValidUntil
    FROM sales.CustomerReturn WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Returul nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Returul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (1, 2)
        THROW 52710, N'Returul este deja recepționat sau anulat.', 1;
    IF @Status = 2 AND @ValidUntil IS NOT NULL AND @ValidUntil < @Today
        THROW 52706, N'Autorizarea returului a expirat.', 1;

    UPDATE l SET QtyReceived = ISNULL(j.QtyReceived, l.QtyAnnounced)
    FROM sales.CustomerReturnLine AS l
    LEFT JOIN OPENJSON(@Lines) WITH (LineId bigint, QtyReceived decimal(19,6)) AS j ON j.LineId = l.Id
    WHERE l.ReturnId = @Id;
    IF EXISTS (SELECT 1 FROM sales.CustomerReturnLine WHERE ReturnId = @Id AND QtyReceived > QtyAnnounced)
        THROW 52701, N'Cantitatea primită depășește cantitatea anunțată; corectați returul înainte de recepție.', 1;
    IF NOT EXISTS (SELECT 1 FROM sales.CustomerReturnLine WHERE ReturnId = @Id AND QtyReceived > 0)
        THROW 52018, N'Recepția are cel puțin o linie cu marfă primită.', 1;

    DELETE t FROM sales.CustomerReturnLot AS t JOIN sales.CustomerReturnLine AS l ON l.Id = t.LineId
    JOIN OPENJSON(@Lots) WITH (Id bigint, QtyBase decimal(19,6)) AS j ON j.Id = t.Id
    WHERE l.ReturnId = @Id AND j.QtyBase <= 0;
    UPDATE t SET QtyBase = j.QtyBase
    FROM sales.CustomerReturnLot AS t JOIN sales.CustomerReturnLine AS l ON l.Id = t.LineId
    JOIN OPENJSON(@Lots) WITH (Id bigint, QtyBase decimal(19,6)) AS j ON j.Id = t.Id
    WHERE l.ReturnId = @Id AND j.QtyBase > 0;
    IF EXISTS (SELECT 1 FROM sales.CustomerReturnLine AS l WHERE l.ReturnId = @Id AND EXISTS (SELECT 1 FROM sales.CustomerReturnLot AS t WHERE t.LineId = l.Id)
               AND l.QtyReceived <> (SELECT SUM(t.QtyBase) FROM sales.CustomerReturnLot AS t WHERE t.LineId = l.Id))
        THROW 52705, N'Loturile primite nu acoperă cantitatea recepționată.', 1;
    IF EXISTS (SELECT 1 FROM sales.CustomerReturnLine AS l WHERE l.ReturnId = @Id AND l.QtyReceived > 0 AND l.DeliveryNoteLineId IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM sales.CustomerReturnLot AS t WHERE t.LineId = l.Id))
        THROW 52705, N'Linia recepționată nu are lotul avizului sursă.', 1;

    IF @NoteId IS NOT NULL
    BEGIN
        DECLARE @Lock bigint = (SELECT Id FROM sales.SalesDeliveryNote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @NoteId);

        UPDATE rl SET UninvoicedQty = CASE WHEN x.OpenQty <= 0 THEN 0 WHEN x.OpenQty >= rl.QtyReceived THEN rl.QtyReceived ELSE x.OpenQty END
        FROM sales.CustomerReturnLine AS rl
        CROSS APPLY (SELECT dl.QtyBase
                         - ISNULL((SELECT SUM(s.QtyBase) FROM sales.SalesDeliveryNoteLine AS s JOIN sales.SalesDeliveryNote AS sd ON sd.Id = s.DeliveryNoteId
                                   WHERE s.ReversalOfLineId = dl.Id AND sd.[Status] IN (1, 3)), 0)
                         - ISNULL((SELECT SUM(k.Qty) FROM core.DocumentLink AS k
                                   WHERE k.SourceDocumentType = N'Sales.DeliveryNote' AND k.SourceLineId = dl.Id AND k.ConsumptionGroup = 'INVOICE'
                                     AND k.State IN (1, 2)), 0)
                         - ISNULL((SELECT SUM(o.UninvoicedQty) FROM sales.CustomerReturnLine AS o WHERE o.DeliveryNoteLineId = dl.Id AND o.ReturnId <> @Id), 0)
                         AS OpenQty
                     FROM sales.SalesDeliveryNoteLine AS dl WHERE dl.Id = rl.DeliveryNoteLineId) AS x
        WHERE rl.ReturnId = @Id AND rl.DeliveryNoteLineId IS NOT NULL;

        UPDATE sales.CustomerReturnLine SET CreditQty = QtyReceived - UninvoicedQty WHERE ReturnId = @Id;

        -- Avizul fara rest de facturat (facturat, stornat sau returnat nefacturat) se inchide; avizul intern al facturii cu livrare e deja inchis.
        UPDATE d SET [Status] = 4, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        FROM sales.SalesDeliveryNote AS d
        WHERE d.Id = @NoteId AND d.IsInvoiceDelivery = 0 AND d.[Status] IN (3, 6, 7)
          AND NOT EXISTS (SELECT 1 FROM sales.SalesDeliveryNoteLine AS l
                          WHERE l.DeliveryNoteId = d.Id
                            AND l.QtyBase
                                - ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLine AS x JOIN sales.SalesDeliveryNote AS xd ON xd.Id = x.DeliveryNoteId
                                          WHERE x.ReversalOfLineId = l.Id AND xd.[Status] = 3), 0)
                                - ISNULL((SELECT SUM(k.Qty) FROM core.DocumentLink AS k
                                          WHERE k.SourceDocumentType = N'Sales.DeliveryNote' AND k.SourceLineId = l.Id AND k.ConsumptionGroup = 'INVOICE'
                                            AND k.State = 2), 0)
                                - ISNULL((SELECT SUM(rl.UninvoicedQty) FROM sales.CustomerReturnLine AS rl WHERE rl.DeliveryNoteLineId = l.Id), 0) > 0);
    END;

    IF @NoteId IS NULL AND EXISTS (SELECT 1 FROM sales.CustomerReturn AS r JOIN core.TransactionType AS tt ON tt.Id = r.TransactionTypeId
                                   WHERE r.Id = @Id AND tt.Behavior = 'Return.Deposit')
        UPDATE sales.CustomerReturnLine SET CreditQty = QtyReceived WHERE ReturnId = @Id;

    UPDATE sales.CustomerReturn SET [Status] = 3, ReceivedAt = SYSUTCDATETIME(), ReceivedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    COMMIT;
    SELECT RowVersion FROM sales.CustomerReturn WHERE Id = @Id;
    SELECT Id, QtyReceived, UninvoicedQty, CreditQty FROM sales.CustomerReturnLine WHERE ReturnId = @Id;
END;
