CREATE OR ALTER PROCEDURE sales.usp_DeliveryOrder_SetStatus
    @CompanyId  int,
    @Id         bigint,
    @From       nvarchar(100),
    @To         tinyint,
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Trecerea dispozitiei intre stari (02.03, V4 3.1): doar din starile date (@From, JSON), altfel 52351. Lansarea retine data si utilizatorul, inchiderea
    -- data; retragerea in ciorna sterge alegerile, iar anularea le pastreaza (istoric). Redeschiderea (6 -> 5) se face doar inainte de primul aviz.
    -- Versiunea se verifica doar cand e data (52017; trecerile automate, de exemplu inchiderea la ultimul aviz, n-o dau). Intoarce RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.DeliveryOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Dispoziția de livrare nu există în firmă.', 1;
    IF @RowVersion IS NOT NULL AND @Current <> @RowVersion
        THROW 52017, N'Dispoziția a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (SELECT TRY_CAST([value] AS tinyint) FROM OPENJSON(@From))
        THROW 52351, N'Dispoziția nu este în starea potrivită pentru această operație.', 1;
    IF @Status = 6 AND @To = 5 AND EXISTS (SELECT 1 FROM sales.SalesDeliveryNote WHERE DeliveryOrderId = @Id AND [Status] <> 9)
        THROW 52351, N'Dispoziția are deja avize; nu se mai redeschide.', 1;

    IF @To = 1
    BEGIN
        DELETE k FROM sales.DeliveryOrderPick AS k JOIN sales.DeliveryOrderLine AS l ON l.Id = k.LineId WHERE l.DeliveryOrderId = @Id;
        UPDATE sales.DeliveryOrderLine SET QtyPicked = 0, DifferenceReasonId = NULL WHERE DeliveryOrderId = @Id;
    END;

    UPDATE sales.DeliveryOrder
    SET [Status] = @To,
        ReleasedAt = CASE WHEN @To = 3 AND @Status = 1 THEN SYSUTCDATETIME() WHEN @To = 1 THEN NULL ELSE ReleasedAt END,
        ReleasedBy = CASE WHEN @To = 3 AND @Status = 1 THEN @UserId WHEN @To = 1 THEN NULL ELSE ReleasedBy END,
        CompletedAt = CASE WHEN @To = 4 THEN SYSUTCDATETIME() ELSE CompletedAt END,
        NeedsRework = CASE WHEN @To IN (1, 9) THEN 0 ELSE NeedsRework END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    COMMIT;
    SELECT RowVersion FROM sales.DeliveryOrder WHERE Id = @Id;
END;
