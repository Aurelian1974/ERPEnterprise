CREATE OR ALTER PROCEDURE sales.usp_PriceSettings_Save
    @CompanyId                   int,
    @PriceDateBasis              tinyint,
    @LineDiscountCombination     tinyint,
    @PromotionsExclusive         bit,
    @DefaultDiscountPresentation tinyint,
    @MaxTotalDiscountPct         decimal(9,4),
    @MinMarginPct                decimal(9,4),
    @BelowMarginAction           tinyint,
    @BelowCostAction             tinyint,
    @RequireOverrideReason       bit,
    @RebateAccrualEnabled        bit,
    @RowVersion                  binary(8),
    @UserId                      int
AS
BEGIN
    -- Salvarea setarilor de pret (02.03, V2 3.10), in tranzactia apelantului. Valori in afara listelor (52011); versiune diferita (52017).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF ISNULL(@PriceDateBasis, 0) NOT IN (1, 2) OR ISNULL(@LineDiscountCombination, 0) NOT IN (1, 2) OR ISNULL(@DefaultDiscountPresentation, 0) NOT IN (1, 2, 3)
       OR @MaxTotalDiscountPct IS NULL OR @MaxTotalDiscountPct NOT BETWEEN 0 AND 100 OR @MinMarginPct IS NULL OR @MinMarginPct NOT BETWEEN -100 AND 100
       OR ISNULL(@BelowMarginAction, 0) NOT IN (1, 2, 3) OR ISNULL(@BelowCostAction, 0) NOT IN (2, 3) OR @PromotionsExclusive IS NULL
       OR @RequireOverrideReason IS NULL OR @RebateAccrualEnabled IS NULL
        THROW 52011, N'Setările de preț nu sunt valide.', 1;

    DECLARE @Current binary(8) = (SELECT RowVersion FROM sales.SalesSettings WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId);
    IF @Current IS NULL OR @Current <> @RowVersion
        THROW 52017, N'Setările au fost schimbate de alt utilizator; reîncărcați datele.', 1;

    UPDATE sales.SalesSettings
    SET PriceDateBasis = @PriceDateBasis, LineDiscountCombination = @LineDiscountCombination, PromotionsExclusive = @PromotionsExclusive,
        DefaultDiscountPresentation = @DefaultDiscountPresentation, MaxTotalDiscountPct = @MaxTotalDiscountPct, MinMarginPct = @MinMarginPct,
        BelowMarginAction = @BelowMarginAction, BelowCostAction = @BelowCostAction, RequireOverrideReason = @RequireOverrideReason,
        RebateAccrualEnabled = @RebateAccrualEnabled, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId;

    SELECT Id, RowVersion FROM sales.SalesSettings WHERE CompanyId = @CompanyId;
END;
