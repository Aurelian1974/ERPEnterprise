CREATE OR ALTER PROCEDURE sales.usp_RebateAccrual_Write
    @CompanyId     int,
    @AgreementId   int,
    @PeriodStart   date,
    @PeriodEnd     date,
    @AccrualDate   date,
    @Turnover      decimal(19,6),
    @TierPct       decimal(9,4),
    @RebateAmount  decimal(19,2),
    @NextThreshold decimal(19,6) = NULL
AS
BEGIN
    -- Estimarea zilnica a rabatului (02.03, V2 3.11, jobul AccrueRebates): un rand pe acord, perioada si zi, rescris la reluare. Nu se conteaza.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM sales.RebateAgreement WHERE Id = @AgreementId AND CompanyId = @CompanyId)
        THROW 52020, N'Acordul de rabat nu există în firmă.', 1;

    UPDATE sales.RebateAccrual WITH (UPDLOCK, HOLDLOCK)
    SET PeriodEnd = @PeriodEnd, Turnover = @Turnover, TierPct = @TierPct, RebateAmount = @RebateAmount, NextThreshold = @NextThreshold, CreatedAt = SYSUTCDATETIME()
    WHERE AgreementId = @AgreementId AND PeriodStart = @PeriodStart AND AccrualDate = @AccrualDate;
    IF @@ROWCOUNT = 0
        INSERT INTO sales.RebateAccrual (AgreementId, PeriodStart, PeriodEnd, AccrualDate, Turnover, TierPct, RebateAmount, NextThreshold)
        VALUES (@AgreementId, @PeriodStart, @PeriodEnd, @AccrualDate, @Turnover, @TierPct, @RebateAmount, @NextThreshold);
END;
