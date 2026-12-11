CREATE OR ALTER PROCEDURE fa.usp_InUseOperation_Reverse
    @CompanyId    int,
    @UserId       int,
    @Id           bigint,
    @RowVersion   binary(8),
    @ReversalDate date,
    @Reason       nvarchar(500)
AS
BEGIN
    -- Stornarea unei miscari sau iesiri validate (02.15 M6 4.4), in tranzactia aplicatiei (SP-03): miscarile documentului se anuleaza cu miscari
    -- REVERSAL la data stornarii (pozitia sursa isi recapata cantitatea si valoarea). Refuzata (65780) cand o pozitie creata de transfer sau restituire
    -- are alte miscari decat intrarea ei. 65750 nu e validat, 65756 data stornarii inaintea documentului. Intoarce pozitiile si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Date date, @Kind tinyint;
    SELECT @Status = Status, @Current = RowVersion, @Date = DocumentDate, @Kind = Kind
    FROM fa.InUseOperation WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Documentul nu există în firma curentă.', 1;
    IF @Status <> 3
        THROW 65750, N'Numai documentul validat se stornează.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Documentul a fost modificat între timp de alt utilizator; reîncărcați-l.', 1;
    IF @ReversalDate < @Date
        THROW 65756, N'Data stornării nu poate fi înaintea datei documentului.', 1;

    DECLARE @DocType varchar(40) = CASE @Kind WHEN 1 THEN 'FixedAssets.InUseTransfer' WHEN 2 THEN 'FixedAssets.InUseReturn' ELSE 'FixedAssets.InUseWriteOff' END;

    -- Documentele ulterioare stornate (efect net zero pe pozitia primita) nu mai blocheaza.
    IF EXISTS (SELECT 1
               FROM fa.InUseOperationLine AS l
               JOIN fa.InUseMovement AS m WITH (UPDLOCK, HOLDLOCK) ON m.InUseRecordId = l.NewRecordId
               WHERE l.OperationId = @Id AND NOT (m.DocumentType = @DocType AND m.DocumentId = @Id)
               GROUP BY m.InUseRecordId, m.DocumentType, m.DocumentId
               HAVING SUM(m.QuantityDelta) <> 0 OR SUM(m.ValueDelta) <> 0)
        THROW 65780, N'Obiectele primite prin acest document au fost mutate, restituite sau casate între timp; stornați întâi documentele ulterioare.', 1;

    INSERT INTO fa.InUseMovement (InUseRecordId, MovementDate, MovementType, DocumentType, DocumentId, QuantityDelta, ValueDelta, CreatedBy)
    SELECT m.InUseRecordId, @ReversalDate, 'REVERSAL', @DocType, @Id, -m.QuantityDelta, -m.ValueDelta, @UserId
    FROM fa.InUseMovement AS m
    WHERE m.DocumentType = @DocType AND m.DocumentId = @Id AND m.MovementType <> 'REVERSAL';

    UPDATE fa.InUseOperation
    SET Status = 8, ReversalDate = @ReversalDate, ReversalReason = @Reason, ReversedAt = SYSUTCDATETIME(), ReversedBy = @UserId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    EXEC fa.usp_InUseOperation_Positions @CompanyId = @CompanyId, @Id = @Id;

    SELECT RowVersion FROM fa.InUseOperation WHERE Id = @Id;
END;
