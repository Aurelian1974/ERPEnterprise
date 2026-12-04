CREATE OR ALTER PROCEDURE sales.usp_DeliveryPlan_SetStatus
    @CompanyId  int,
    @Id         bigint,
    @From       nvarchar(100),
    @To         tinyint,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Starea planului (02.03, V4 3.4): Planificat -> Incarcat -> Plecat -> Incheiat, doar din starile date (52351). Plecarea avizelor o face aplicatia
    -- (sales.usp_DeliveryNote_Dispatch), dupa verificarea UIT. Lipsa (52020); versiune (52017). Intoarce RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.DeliveryPlan WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Planul de livrare nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Planul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (SELECT TRY_CAST([value] AS tinyint) FROM OPENJSON(@From))
        THROW 52351, N'Planul nu este în starea potrivită pentru această operație.', 1;
    UPDATE sales.DeliveryPlan
    SET [Status] = @To, DispatchedAt = CASE WHEN @To = 6 THEN SYSUTCDATETIME() ELSE DispatchedAt END,
        CompletedAt = CASE WHEN @To = 4 THEN SYSUTCDATETIME() ELSE CompletedAt END, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;
    COMMIT;
    SELECT RowVersion FROM sales.DeliveryPlan WHERE Id = @Id;
END;
