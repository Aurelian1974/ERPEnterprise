CREATE OR ALTER PROCEDURE sales.usp_BillingPlan_Index
    @CompanyId     int,
    @Id            bigint,
    @EffectiveFrom date,
    @Pct           decimal(9,4),
    @Source        tinyint,
    @UserId        int,
    @Reference     nvarchar(60) = NULL,
    @BaseRate      decimal(19,6) = NULL
AS
BEGIN
    -- Indexarea planului (02.03, V5 3.6): preturile liniilor valabile de la data data × (1 + procent), rotunjite la 4 zecimale, cu randul de istoric (valoarea
    -- unei perioade inainte si dupa) si referinta procentului. Source 1 procent fix · 2 IPC · 3 manual · 4 curs (@BaseRate devine cursul de referinta al
    -- planului). Lipsa (52020). Intoarce versiunea noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    IF NOT EXISTS (SELECT 1 FROM sales.BillingPlan WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId)
        THROW 52020, N'Planul de facturare nu există în firmă.', 1;

    DECLARE @Before decimal(19,4) = ISNULL((SELECT SUM(ROUND(Qty * UnitPrice, 2)) FROM sales.BillingPlanLine
                                            WHERE PlanId = @Id AND (ValidTo IS NULL OR ValidTo >= @EffectiveFrom)), 0);
    UPDATE sales.BillingPlanLine SET UnitPrice = ROUND(UnitPrice * (1 + @Pct / 100), 4)
    WHERE PlanId = @Id AND (ValidTo IS NULL OR ValidTo >= @EffectiveFrom);
    DECLARE @After decimal(19,4) = ISNULL((SELECT SUM(ROUND(Qty * UnitPrice, 2)) FROM sales.BillingPlanLine
                                           WHERE PlanId = @Id AND (ValidTo IS NULL OR ValidTo >= @EffectiveFrom)), 0);
    INSERT INTO sales.BillingPlanIndexation (PlanId, EffectiveFrom, Pct, Source, AmountBefore, AmountAfter, CreatedBy, Reference)
    VALUES (@Id, @EffectiveFrom, @Pct, @Source, @Before, @After, @UserId, @Reference);
    UPDATE sales.BillingPlan SET IndexationBaseRate = ISNULL(@BaseRate, IndexationBaseRate), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    COMMIT;
    SELECT RowVersion FROM sales.BillingPlan WHERE Id = @Id;
END;
