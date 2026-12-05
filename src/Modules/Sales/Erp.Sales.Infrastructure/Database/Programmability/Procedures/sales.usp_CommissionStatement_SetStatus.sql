CREATE OR ALTER PROCEDURE sales.usp_CommissionStatement_SetStatus
    @CompanyId  int,
    @Id         bigint,
    @Status     tinyint,
    @RowVersion binary(8),
    @UserId     int
AS
BEGIN
    -- Aprobarea (2) si exportul (3) unui extras de comision (02.03, V7 3.4): se aproba doar extrasul calculat, de altcineva decat agentul lui (52823);
    -- se exporta doar cel aprobat; orice alta trecere e refuzata (52820). Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Current binary(8), @Old tinyint, @AgentUserId int;
    SELECT @Current = s.RowVersion, @Old = s.[Status], @AgentUserId = a.UserId
    FROM sales.CommissionStatement AS s WITH (UPDLOCK, HOLDLOCK) JOIN sales.SalesAgent AS a ON a.Id = s.AgentId
    WHERE s.Id = @Id AND s.CompanyId = @CompanyId;
    IF @Current IS NULL
        THROW 52020, N'Extrasul de comision nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Extrasul de comision a fost schimbat de alt utilizator; reîncărcați datele.', 1;
    IF NOT ((@Status = 2 AND @Old = 1) OR (@Status = 3 AND @Old = 2))
        THROW 52820, N'Extrasul de comision nu poate trece în această stare.', 1;
    IF @Status = 2 AND @AgentUserId = @UserId
        THROW 52823, N'Agentul nu își poate aproba propriul extras de comision.', 1;

    UPDATE sales.CommissionStatement
    SET [Status] = @Status, ApprovedAt = CASE WHEN @Status = 2 THEN SYSUTCDATETIME() ELSE ApprovedAt END, ApprovedBy = CASE WHEN @Status = 2 THEN @UserId ELSE ApprovedBy END,
        ExportedAt = CASE WHEN @Status = 3 THEN SYSUTCDATETIME() ELSE ExportedAt END
    WHERE Id = @Id;

    COMMIT;
    SELECT Id, RowVersion FROM sales.CommissionStatement WHERE Id = @Id;
END;
GO
