CREATE OR ALTER PROCEDURE sales.usp_Proforma_Payment
    @CompanyId        int,
    @Id               bigint,
    @Link             bit,
    @SourceModule     nvarchar(30) = NULL,
    @SourceDocumentId bigint = NULL,
    @SourceLineId     bigint = NULL,
    @Number           nvarchar(30) = NULL,
    @PaymentDate      date = NULL,
    @Amount           decimal(19,4) = NULL,
    @AmountRon        decimal(19,4) = NULL,
    @MatchedBy        tinyint = 2,
    @PaymentId        bigint = NULL,
    @UserId           int
AS
BEGIN
    -- Legarea (@Link 1) sau dezlegarea (@Link 0, @PaymentId) unei incasari de proforma (V3 3.11). Doar proforma emisa sau incasata (52201); aceeasi linie de
    -- incasare o singura data (manual 52021; automat, mesajul redistribuit, se ignora). PaidAmount = suma legaturilor active; Incasata (4) cand acopera totalul, altfel Emisa (3).
    -- Comanda sursa isi pierde AdvanceHold cand incasarile proformelor ei acopera avansul (AdvanceReleased = 1 in rezultat).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @OrderId bigint;
    SELECT @Status = [Status], @OrderId = SalesOrderId FROM sales.SalesProforma WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Proforma nu există în firmă.', 1;
    IF @Status NOT IN (3, 4)
        THROW 52201, N'Încasările se leagă doar de o proformă emisă.', 1;

    IF @Link = 1
    BEGIN
        DECLARE @Already bit = CASE WHEN EXISTS (SELECT 1 FROM sales.SalesProformaPayment WHERE ProformaId = @Id AND SourceModule = @SourceModule
                                                 AND SourceLineId = @SourceLineId AND UnlinkedAt IS NULL) THEN 1 ELSE 0 END;
        IF @Already = 1 AND @MatchedBy = 2
            THROW 52021, N'Încasarea este deja legată de proformă.', 1;
        IF @Already = 0
        INSERT INTO sales.SalesProformaPayment (ProformaId, SourceModule, SourceDocumentId, SourceLineId, Number, PaymentDate, Amount, AmountRon, MatchedBy, LinkedBy)
        VALUES (@Id, @SourceModule, @SourceDocumentId, @SourceLineId, @Number, @PaymentDate, @Amount, @AmountRon, @MatchedBy, @UserId);
    END
    ELSE
    BEGIN
        UPDATE sales.SalesProformaPayment SET UnlinkedAt = SYSUTCDATETIME(), UnlinkedBy = @UserId WHERE Id = @PaymentId AND ProformaId = @Id AND UnlinkedAt IS NULL;
        IF @@ROWCOUNT = 0
            THROW 52020, N'Încasarea nu este legată de proformă.', 1;
    END;

    UPDATE p SET PaidAmount = x.Paid, [Status] = CASE WHEN x.Paid >= p.TotalAmount THEN 4 ELSE 3 END,
        PaidAt = CASE WHEN x.Paid >= p.TotalAmount THEN ISNULL(p.PaidAt, SYSUTCDATETIME()) END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM sales.SalesProforma AS p
    CROSS APPLY (SELECT ISNULL(SUM(Amount), 0) AS Paid FROM sales.SalesProformaPayment WHERE ProformaId = p.Id AND UnlinkedAt IS NULL) AS x
    WHERE p.Id = @Id;

    DECLARE @Released bit = 0;
    IF @OrderId IS NOT NULL
       AND EXISTS (SELECT 1 FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @OrderId AND AdvanceHold = 1
                   AND AdvanceAmount <= (SELECT ISNULL(SUM(PaidAmount), 0) FROM sales.SalesProforma WHERE SalesOrderId = @OrderId AND [Status] IN (3, 4)))
    BEGIN
        UPDATE sales.SalesOrder SET AdvanceHold = 0, AdvanceReleasedAt = SYSUTCDATETIME(), AdvanceReleasedBy = @UserId, ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        WHERE Id = @OrderId;
        SET @Released = 1;
    END;
    COMMIT;

    SELECT p.Id, p.Number, p.[Status], p.PaidAmount, p.TotalAmount, p.SalesOrderId, @Released AS AdvanceReleased, p.RowVersion
    FROM sales.SalesProforma AS p WHERE p.Id = @Id;
END;
