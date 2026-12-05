CREATE OR ALTER PROCEDURE sales.usp_RebateSettlement_Calculate
    @CompanyId      int,
    @AgreementId    int,
    @PeriodFrom     date,
    @PeriodTo       date,
    @Today          date,
    @TurnoverNet    decimal(19,6),
    @TierPct        decimal(9,4),
    @RebateAmount   decimal(19,2),
    @AlreadyGranted decimal(19,2),
    @Vat            sales.RebateVatList READONLY,
    @UserId         int
AS
BEGIN
    -- Decontul de rabat al unei perioade incheiate (02.03, V6 3.5), in tranzactia apelantului; sumele vin calculate din aplicatie (precizia Nucleului).
    -- Acord inexistent sau neactiv (52020, 52117); perioada neincheiata (52730); al doilea decont pentru aceeasi perioada (52731); defalcarea pe cote
    -- are suma rabatului de acordat (52117).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM sales.RebateAgreement WITH (UPDLOCK, HOLDLOCK) WHERE Id = @AgreementId AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 52020, N'Acordul de rabat nu există în firmă.', 1;
    IF @Status = 1
        THROW 52117, N'Acordul în ciornă nu are deconturi; activați-l.', 1;
    IF @PeriodTo < @PeriodFrom OR @PeriodTo >= @Today
        THROW 52730, N'Perioada acordului nu s-a încheiat; decontul se calculează după ultima ei zi.', 1;
    IF EXISTS (SELECT 1 FROM sales.RebateSettlement WHERE AgreementId = @AgreementId AND PeriodFrom <= @PeriodTo AND PeriodTo >= @PeriodFrom)
        THROW 52731, N'Perioada are deja un decont de rabat.', 1;

    DECLARE @ToGrant decimal(19,2) = CASE WHEN @RebateAmount > @AlreadyGranted THEN @RebateAmount - @AlreadyGranted ELSE 0 END;
    IF ISNULL((SELECT SUM(RebateAmount) FROM @Vat), 0) <> @ToGrant
        THROW 52117, N'Defalcarea pe cote de TVA nu are suma rabatului de acordat.', 1;

    INSERT INTO sales.RebateSettlement (CompanyId, AgreementId, PeriodFrom, PeriodTo, TurnoverNet, TierPct, RebateAmount, AlreadyGranted, ToGrant, CreatedBy)
    VALUES (@CompanyId, @AgreementId, @PeriodFrom, @PeriodTo, @TurnoverNet, @TierPct, @RebateAmount, @AlreadyGranted, @ToGrant, @UserId);
    DECLARE @Id bigint = SCOPE_IDENTITY();
    INSERT INTO sales.RebateSettlementVat (SettlementId, VatRateId, VatPercent, VatCategoryCode, VatExemptionReasonId, BaseAmount, RebateAmount)
    SELECT @Id, VatRateId, VatPercent, VatCategoryCode, VatExemptionReasonId, BaseAmount, RebateAmount FROM @Vat;

    SELECT Id, RowVersion FROM sales.RebateSettlement WHERE Id = @Id;
END;
