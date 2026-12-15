CREATE OR ALTER PROCEDURE sales.usp_SalesApproval_AuthorLimit
    @CompanyId    int,
    @UserId       int,
    @DocumentType tinyint
AS
BEGIN
    -- Plafonul autorului unui document (V3 3.8, macheta v3-11): din regulile active de tip 2 ale rolurilor lui in firma, valoarea neta maxima si zilele de
    -- plata in plus cele mai mari (NULL = fara limita, cand o regula nu are limita). HasRule = 0: autorul nu are nicio regula (orice document cere aprobare);
    -- IsAdmin: administratorul sau utilizatorul de sistem nu cere aprobare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Mine TABLE (RoleId int PRIMARY KEY);
    INSERT INTO @Mine (RoleId) SELECT DISTINCT RoleId FROM core.fn_AssignmentScope(@UserId) WHERE CompanyId = @CompanyId;

    SELECT CAST(CASE WHEN COUNT(r.Id) > 0 THEN 1 ELSE 0 END AS bit) AS HasRule,
           CASE WHEN COUNT(r.Id) = 0 OR COUNT(r.Id) > COUNT(r.MaxNetAmountRon) THEN NULL ELSE MAX(r.MaxNetAmountRon) END AS MaxNetAmountRon,
           CASE WHEN COUNT(r.Id) = 0 OR COUNT(r.Id) > COUNT(r.MaxExtraPaymentDays) THEN NULL ELSE MAX(r.MaxExtraPaymentDays) END AS MaxExtraPaymentDays,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM @Mine AS m JOIN core.Role AS ro ON ro.Id = m.RoleId WHERE ro.Code = N'ADMIN')
                       OR EXISTS (SELECT 1 FROM core.[User] AS u WHERE u.Id = @UserId AND u.IsSystem = 1) THEN 1 ELSE 0 END AS bit) AS IsAdmin
    FROM sales.SalesApprovalRule AS r
    JOIN @Mine AS m ON m.RoleId = r.RoleId
    WHERE r.CompanyId = @CompanyId AND r.Kind = 2 AND r.IsActive = 1 AND r.AppliesTo IN (@DocumentType, 3);
END;
