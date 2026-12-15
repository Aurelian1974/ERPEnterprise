CREATE OR ALTER PROCEDURE sales.usp_SalesApprovalRule_List
    @CompanyId int,
    @Kind      tinyint = NULL
AS
BEGIN
    -- Regulile de aprobare ale firmei (V2 3.9, V3 3.8), pe tip, nivel si rol.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT r.Id, r.Kind, r.AppliesTo, r.[Level], r.RoleId, ro.Code AS RoleCode, ro.Name AS RoleName, r.MaxNetAmountRon, r.MaxExtraPaymentDays,
           r.MaxManualDiscountPct, r.MaxTotalDiscountPct, r.MinMarginPct, r.AllowBelowCost, r.IsActive, r.RowVersion
    FROM sales.SalesApprovalRule AS r JOIN core.Role AS ro ON ro.Id = r.RoleId
    WHERE r.CompanyId = @CompanyId AND (@Kind IS NULL OR r.Kind = @Kind)
    ORDER BY r.Kind, r.[Level], ro.Code;
END;