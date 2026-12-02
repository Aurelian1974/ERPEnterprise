CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_Recount
    @CompanyId int,
    @Id        bigint,
    @LineIds   nvarchar(max),
    @ActorId   int
AS
BEGIN
    -- Renumararea unica a liniilor cu diferente (02.04, A4 4.3 pasul 4): liniile alese isi pastreaza prima numarare in PreviousCountedQty, se golesc (numarata, acceptata,
    -- refuzata, valori, urmarire, diferente) si NIR-ul revine in „In numarare”; celelalte linii raman neatinse. Doar un NIR oarb in ciorna, cu numararea incheiata si
    -- renumararea nefolosita: 53301; linie straina NIR-ului: 53016; NIR lipsa: 53017. Legaturile in ciorna le reface handlerul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Blind bit, @Closed datetime2(3), @Used bit;
    SELECT @Status = [Status], @Blind = IsBlind, @Closed = CountingClosedAt, @Used = RecountUsed
    FROM purch.GoodsReceipt WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'NIR-ul nu există.', 1;
    IF @Status <> 1 OR @Blind = 0 OR @Closed IS NULL OR @Used = 1
        THROW 53301, N'Renumărarea se poate cere o singură dată, pentru un NIR cu recepție oarbă, în ciornă, după încheierea numărării.', 1;

    DECLARE @Ids TABLE (LineId bigint NOT NULL PRIMARY KEY);
    INSERT INTO @Ids SELECT DISTINCT CAST([value] AS bigint) FROM OPENJSON(@LineIds);
    IF NOT EXISTS (SELECT 1 FROM @Ids) OR EXISTS (SELECT 1 FROM @Ids AS i WHERE NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS l WHERE l.Id = i.LineId AND l.ReceiptId = @Id))
        THROW 53016, N'Alegeți liniile de renumărat; o linie nu aparține acestui NIR.', 1;

    DELETE t FROM purch.GoodsReceiptLineTracking AS t JOIN @Ids AS i ON i.LineId = t.LineId;
    DELETE d FROM purch.GoodsReceiptDiscrepancy AS d JOIN @Ids AS i ON i.LineId = d.LineId;
    UPDATE l
    SET PreviousCountedQty = l.CountedQty, CountedQty = 0, AcceptedQty = 0, RefusedQty = 0, NetAmount = 0, NetAmountRon = 0, VatAmountRon = 0
    FROM purch.GoodsReceiptLine AS l JOIN @Ids AS i ON i.LineId = l.Id;

    UPDATE purch.GoodsReceipt
    SET [Status] = 2, RecountUsed = 1, CountingClosedAt = NULL,
        NetAmount = (SELECT ISNULL(SUM(NetAmount), 0) FROM purch.GoodsReceiptLine WHERE ReceiptId = @Id),
        NetAmountRon = (SELECT ISNULL(SUM(NetAmountRon), 0) FROM purch.GoodsReceiptLine WHERE ReceiptId = @Id),
        VatAmountRon = (SELECT ISNULL(SUM(VatAmountRon), 0) FROM purch.GoodsReceiptLine WHERE ReceiptId = @Id),
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    WHERE Id = @Id;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.GoodsReceipt', @DocumentId = @Id,
        @FromStatus = 1, @ToStatus = 2, @Reason = N'Renumărare', @UserId = @ActorId;

    SELECT RowVersion FROM purch.GoodsReceipt WHERE Id = @Id;
END;
