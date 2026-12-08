CREATE OR ALTER PROCEDURE purch.usp_PerformanceSettings_Save
    @CompanyId                 int,
    @OtdEarlyDays              tinyint,
    @OtdLateDays               tinyint,
    @CompleteTolerancePct      decimal(9,4),
    @ScoreWeightDelivery       tinyint,
    @ScoreWeightQuality        tinyint,
    @ScoreWeightPrice          tinyint,
    @ScoreWeightInvoicing      tinyint,
    @ScoreWeightResponsiveness tinyint,
    @ClassAMin                 decimal(9,4),
    @ClassBMin                 decimal(9,4),
    @MinDeliveriesForScore     smallint,
    @LeadTimeProposalDays      decimal(9,4),
    @EvaluationFrequencyMonths tinyint,
    @EvaluationMinSpendRon     decimal(19,4),
    @AutoWeightPct             tinyint,
    @BuyerDataScope            tinyint,
    @SingleSourceSharePct      decimal(9,4),
    @RowVersion                binary(8),
    @UserId                    int
AS
BEGIN
    -- Setarile performantei si ale evaluarii (02.04 A7 3.6). Ponderile care nu dau 100 sau clasele in alta ordine: 53803; celelalte valori in afara intervalelor:
    -- 53008; versiune diferita 53014; firma fara rand de setari 53015 (ca la usp_ReceiptSettings_Save).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ScoreWeightDelivery IS NULL OR @ScoreWeightQuality IS NULL OR @ScoreWeightPrice IS NULL OR @ScoreWeightInvoicing IS NULL OR @ScoreWeightResponsiveness IS NULL
       OR @ClassAMin IS NULL OR @ClassBMin IS NULL
       OR CAST(@ScoreWeightDelivery AS int) + @ScoreWeightQuality + @ScoreWeightPrice + @ScoreWeightInvoicing + @ScoreWeightResponsiveness <> 100
       OR NOT (@ClassBMin >= 0 AND @ClassBMin < @ClassAMin AND @ClassAMin <= 100)
        THROW 53803, N'Ponderile notelor trebuie să dea 100, iar pragul clasei B să fie sub pragul clasei A (cel mult 100).', 1;

    IF @OtdEarlyDays IS NULL OR @OtdLateDays IS NULL OR @CompleteTolerancePct IS NULL OR @MinDeliveriesForScore IS NULL OR @LeadTimeProposalDays IS NULL
       OR @EvaluationFrequencyMonths IS NULL OR @EvaluationMinSpendRon IS NULL OR @AutoWeightPct IS NULL OR @BuyerDataScope IS NULL OR @SingleSourceSharePct IS NULL
       OR @OtdEarlyDays > 30 OR @OtdLateDays > 30 OR @CompleteTolerancePct NOT BETWEEN 0 AND 100 OR @MinDeliveriesForScore NOT BETWEEN 1 AND 1000
       OR @LeadTimeProposalDays NOT BETWEEN 0 AND 365 OR @EvaluationFrequencyMonths NOT BETWEEN 1 AND 60 OR @EvaluationMinSpendRon < 0 OR @AutoWeightPct > 100
       OR @BuyerDataScope NOT IN (0, 1) OR @SingleSourceSharePct NOT BETWEEN 0 AND 100
        THROW 53008, N'Setările performanței nu sunt valide: verificați intervalele zilelor, procentelor, livrărilor minime și frecvenței evaluării.', 1;

    UPDATE purch.PurchaseSettings
    SET OtdEarlyDays = @OtdEarlyDays, OtdLateDays = @OtdLateDays, CompleteTolerancePct = @CompleteTolerancePct, ScoreWeightDelivery = @ScoreWeightDelivery,
        ScoreWeightQuality = @ScoreWeightQuality, ScoreWeightPrice = @ScoreWeightPrice, ScoreWeightInvoicing = @ScoreWeightInvoicing,
        ScoreWeightResponsiveness = @ScoreWeightResponsiveness, ClassAMin = @ClassAMin, ClassBMin = @ClassBMin, MinDeliveriesForScore = @MinDeliveriesForScore,
        LeadTimeProposalDays = @LeadTimeProposalDays, EvaluationFrequencyMonths = @EvaluationFrequencyMonths, EvaluationMinSpendRon = @EvaluationMinSpendRon,
        AutoWeightPct = @AutoWeightPct, BuyerDataScope = @BuyerDataScope, SingleSourceSharePct = @SingleSourceSharePct, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId AND RowVersion = @RowVersion;
    IF @@ROWCOUNT = 0
    BEGIN
        IF EXISTS (SELECT 1 FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId)
            THROW 53014, N'Setările de achiziții au fost modificate de alt utilizator; reîncărcați datele.', 1;
        THROW 53015, N'Firma nu are setări de achiziții; deschideți mai întâi configurarea modulului.', 1;
    END;

    SELECT RowVersion FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId;
END;
GO
