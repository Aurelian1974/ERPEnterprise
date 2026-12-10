CREATE OR ALTER PROCEDURE fa.usp_Construction_ReverseCost
    @CompanyId      int,
    @UserId         int,
    @CostId         bigint,
    @ReversalDate   date,
    @Reason         nvarchar(500)
AS
BEGIN
    -- Stornarea unui cost al investitiei in curs (02.15 M2 3.5, pasul M2.5a): costul activ (65120) trece in starea 3, cat timp acumulatul ramas acopera decontatul
    -- (65106; dobanda doar IFRS fata de partea ei nedecontata; decontarile in ciorna le verifica apelantul pe SETTLE_CIP). Legatura CIP_IN a facturii si nota de stornare a manoperei le fac apelantii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ConstructionId bigint, @Status tinyint, @Amount decimal(19,2), @CostDate date, @IfrsOnly bit;
    SELECT @ConstructionId = c.ConstructionId, @Status = c.Status, @Amount = c.Amount, @CostDate = c.CostDate, @IfrsOnly = c.IfrsOnly
    FROM fa.ConstructionCost AS c
    JOIN fa.ConstructionInProgress AS p WITH (UPDLOCK, HOLDLOCK) ON p.Id = c.ConstructionId
    WHERE c.Id = @CostId AND p.CompanyId = @CompanyId;
    IF @ConstructionId IS NULL
        THROW 65015, N'Costul nu există în firma curentă.', 1;
    IF @Status <> 2
        THROW 65120, N'Costul este deja stornat.', 1;
    IF @ReversalDate < @CostDate
        THROW 65121, N'Data stornării nu poate fi înaintea costului.', 1;
    IF NULLIF(LTRIM(RTRIM(@Reason)), N'') IS NULL
        THROW 65121, N'Motivul stornării este obligatoriu.', 1;
    IF (SELECT CASE WHEN @IfrsOnly = 1 THEN IfrsOnlyAmount - IfrsOnlySettled ELSE AccumulatedAmount - SettledAmount END
        FROM fa.ConstructionInProgress WHERE Id = @ConstructionId) < @Amount
        THROW 65106, N'Costul a fost deja decontat pe mijloace fixe: stornați întâi decontarea.', 1;

    UPDATE fa.ConstructionCost
    SET Status = 3, ReversalDate = @ReversalDate, ReversalReason = @Reason, ReversedAt = SYSUTCDATETIME(), ReversedBy = @UserId
    WHERE Id = @CostId;

    EXEC fa.usp_Construction_Refresh @CompanyId = @CompanyId, @Id = @ConstructionId;
    UPDATE fa.ConstructionInProgress SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @ConstructionId;

    SELECT Id, RowVersion FROM fa.ConstructionInProgress WHERE Id = @ConstructionId;
END;
