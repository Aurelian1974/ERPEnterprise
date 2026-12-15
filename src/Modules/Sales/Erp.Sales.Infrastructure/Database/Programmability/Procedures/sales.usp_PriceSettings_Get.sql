CREATE OR ALTER PROCEDURE sales.usp_PriceSettings_Get
    @CompanyId int
AS
BEGIN
    -- Setarile de pret ale firmei (02.03, V2 3.10, macheta v2-09); randul exista dupa sales.usp_SalesSettings_Ensure.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT s.PriceDateBasis, s.LineDiscountCombination, s.PromotionsExclusive, s.DefaultDiscountPresentation, s.MaxTotalDiscountPct, s.MinMarginPct,
           s.BelowMarginAction, s.BelowCostAction, s.RequireOverrideReason, s.RebateAccrualEnabled, s.RowVersion
    FROM sales.SalesSettings AS s WHERE s.CompanyId = @CompanyId;
END;
