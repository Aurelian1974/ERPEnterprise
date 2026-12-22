CREATE OR ALTER PROCEDURE sales.usp_BillingPlan_Index
    @CompanyId     int,
    @Id            bigint,
    @EffectiveFrom date,
    @Pct           decimal(9,4),
    @Source        tinyint,
    @UserId        int,
    @AmountBefore  decimal(19,4),
    @AmountAfter   decimal(19,4),
    @RowVersion    binary(8),
    @Reference     nvarchar(60) = NULL,
    @BaseRate      decimal(19,6) = NULL
AS
BEGIN
    -- Indexarea planului (02.03, V5 3.6): preturile liniilor valabile de la data data × (1 + procent), rotunjite la 4 zecimale, cu randul de istoric (valoarea
    -- unei perioade inainte si dupa, calculata in aplicatie cu precizia firmei, NET-14) si referinta procentului. Source 1 procent fix · 2 IPC · 3 manual · 4 curs (@BaseRate devine cursul de referinta al
    -- planului). Valorile vin dintr-o citire fara blocare, deci versiunea citita se verifica sub blocare: lipsa (52020); versiune diferita (52017).
    -- Intoarce versiunea noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @Current binary(8) = (SELECT RowVersion FROM sales.BillingPlan WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Current IS NULL
        THROW 52020, N'Planul de facturare nu există în firmă.', 1;
    IF @RowVersion IS NULL OR @Current <> @RowVersion
        THROW 52017, N'Planul a fost schimbat de alt utilizator; reîncărcați datele.', 1;

    UPDATE sales.BillingPlanLine SET UnitPrice = ROUND(UnitPrice * (1 + @Pct / 100), 4)
    WHERE PlanId = @Id AND (ValidTo IS NULL OR ValidTo >= @EffectiveFrom);
    INSERT INTO sales.BillingPlanIndexation (PlanId, EffectiveFrom, Pct, Source, AmountBefore, AmountAfter, CreatedBy, Reference)
    VALUES (@Id, @EffectiveFrom, @Pct, @Source, @AmountBefore, @AmountAfter, @UserId, @Reference);
    UPDATE sales.BillingPlan SET IndexationBaseRate = ISNULL(@BaseRate, IndexationBaseRate), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    COMMIT;
    SELECT RowVersion FROM sales.BillingPlan WHERE Id = @Id;
END;
