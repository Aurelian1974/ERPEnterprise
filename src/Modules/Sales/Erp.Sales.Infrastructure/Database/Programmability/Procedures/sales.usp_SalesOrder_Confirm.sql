CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_Confirm
    @CompanyId             int,
    @Id                    bigint,
    @Number                nvarchar(30),
    @CreditHold            bit,
    @CreditHoldReason      tinyint = NULL,
    @AdvancePct            decimal(9,4) = NULL,
    @AdvanceAmount         decimal(19,4),
    @AdvanceHold           bit,
    @ApprovedNetAmountRon  decimal(19,4),
    @ApprovalSourceQuoteId bigint = NULL,
    @Schedules             nvarchar(max),
    @RowVersion            binary(8),
    @UserId                int
AS
BEGIN
    -- Confirma comanda (V3 3.5, 4.4): din Ciorna sau De aprobat dupa aprobare (altfel 52201; importata cu linii nerezolvate 52212), cu numarul alocat de aplicatie in tranzactia ei, semnele de credit si avans si datele
    -- promise pe livrari calculate de aplicatie (@Schedules: [{ ScheduleId, PromisedDate, IsPromiseManual, PromiseRiskDate, IsInReservationHorizon }]).
    -- Lipsa (52020); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion FROM sales.SalesOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Comanda nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Comanda a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status NOT IN (1, 2)
        THROW 52201, N'Se confirmă doar o comandă în ciornă sau aprobată.', 1;
    IF EXISTS (SELECT 1 FROM sales.SalesOrder AS o JOIN sales.SalesOrderImportLine AS il ON il.MessageId = o.ImportMessageId
               WHERE o.Id = @Id AND il.MatchStatus IN (2, 3, 4))
        THROW 52212, N'Comanda importată are linii nerezolvate (probabile, fără potrivire sau nelistate).', 1;

    UPDATE sales.SalesOrder SET [Status] = 3, Number = ISNULL(Number, @Number), CreditHold = @CreditHold, CreditHoldReason = @CreditHoldReason,
        AdvancePct = ISNULL(@AdvancePct, AdvancePct), AdvanceAmount = @AdvanceAmount, AdvanceHold = @AdvanceHold, ApprovedNetAmountRon = @ApprovedNetAmountRon, ApprovalSourceQuoteId = @ApprovalSourceQuoteId,
        ConfirmedAt = SYSUTCDATETIME(), ConfirmedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    EXEC sales.usp_SalesOrder_SetPromises @CompanyId = @CompanyId, @Id = @Id, @Schedules = @Schedules;

    COMMIT;
    SELECT Id, Number, [Status], Revision, RowVersion FROM sales.SalesOrder WHERE Id = @Id;
END;
