CREATE OR ALTER PROCEDURE sales.usp_DeliveryNote_ValidateReversal
    @CompanyId  int,
    @Id         bigint,
    @Number     nvarchar(30),
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Validarea stornarii in ciorna a refuzului (02.03, V4 3.8): marfa a ajuns inapoi in depozit; stornarea primeste numarul si trece in Validat. Originalul
    -- trebuie sa fie inca validat, plecat sau livrat (52201). Intoarce antetul (Id, RowVersion) si loturile (Id, LineId, ReversalOfLotId).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8), @IsReversal bit, @OriginalId bigint;
    SELECT @Status = [Status], @Current = RowVersion, @IsReversal = IsReversal, @OriginalId = ReversalOfId
    FROM sales.SalesDeliveryNote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Avizul nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Avizul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @IsReversal = 0 OR @Status <> 1
        THROW 52359, N'Se validează aici doar stornarea în ciornă a unui refuz.', 1;
    IF NOT EXISTS (SELECT 1 FROM sales.SalesDeliveryNote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @OriginalId AND [Status] IN (3, 6, 7))
        THROW 52201, N'Avizul stornat nu mai este validat (a fost facturat sau stornat integral).', 1;

    UPDATE sales.SalesDeliveryNote SET Number = @Number, [Status] = 3, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(),
        ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;

    SELECT Id, RowVersion FROM sales.SalesDeliveryNote WHERE Id = @Id;
    SELECT t.Id, t.LineId, t.ReversalOfLotId FROM sales.SalesDeliveryNoteLot AS t JOIN sales.SalesDeliveryNoteLine AS l ON l.Id = t.LineId
    WHERE l.DeliveryNoteId = @Id;
END;
