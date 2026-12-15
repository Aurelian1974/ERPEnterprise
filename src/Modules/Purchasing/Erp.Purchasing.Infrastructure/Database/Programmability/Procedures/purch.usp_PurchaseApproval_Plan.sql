CREATE OR ALTER PROCEDURE purch.usp_PurchaseApproval_Plan
    @CompanyId    int,
    @DocumentType varchar(40),
    @DocumentId   bigint
AS
BEGIN
    -- Planul de aprobare al unui document (02.04, A2 6, IPurchaseApprovalService.PlanAsync), calculat pe valoarea lui curenta in lei si pe regulile active
    -- (aceeasi regula ca la trimitere). Azi doar comenzile. Seturile: 1 nivelul cerut si valoarea de baza (gol daca documentul lipseste), 2 pasii
    -- 1..nivelul cerut, 3 utilizatorii pasilor cu lista de utilizatori.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @DocumentType <> 'PurchaseOrder'
        THROW 53016, N'Tipul de document nu are aprobare în această versiune.', 1;

    DECLARE @Net decimal(19,4), @NetRon decimal(19,4);
    SELECT @Net = NetAmount, @NetRon = NetAmountRon FROM purch.PurchaseOrder WHERE Id = @DocumentId AND CompanyId = @CompanyId;
    IF @NetRon IS NULL
    BEGIN
        SELECT CAST(NULL AS tinyint) AS RequiredLevel, CAST(NULL AS decimal(19,4)) AS BasisValueRon WHERE 1 = 0;
        SELECT CAST(NULL AS tinyint) AS [Level], CAST(NULL AS tinyint) AS ApproverKind, CAST(NULL AS int) AS ApproverRoleId, CAST(NULL AS tinyint) AS MinApprovers WHERE 1 = 0;
        SELECT CAST(NULL AS tinyint) AS [Level], CAST(NULL AS int) AS UserId WHERE 1 = 0;
        RETURN;
    END;

    DECLARE @CostCenter int = (SELECT CASE WHEN COUNT(DISTINCT ISNULL(CostCenterId, 0)) = 1 THEN MAX(CostCenterId) END FROM purch.PurchaseOrderLine WHERE OrderId = @DocumentId);
    DECLARE @MaxLineRon decimal(19,4) = (SELECT MAX(NetAmount) FROM purch.PurchaseOrderLine WHERE OrderId = @DocumentId) * CASE WHEN @Net = 0 THEN 1 ELSE @NetRon / @Net END;
    DECLARE @Required tinyint = ISNULL((SELECT MAX(s.[Level]) FROM purch.fn_ApprovalSteps(@CompanyId, @DocumentType, @CostCenter) AS s
                                        WHERE (s.Basis = 1 AND s.ThresholdRon <= @NetRon) OR (s.Basis = 2 AND s.ThresholdRon <= @MaxLineRon)), 0);

    SELECT @Required AS RequiredLevel, @NetRon AS BasisValueRon;
    SELECT s.[Level], s.ApproverKind, s.ApproverRoleId, s.MinApprovers FROM purch.fn_ApprovalSteps(@CompanyId, @DocumentType, @CostCenter) AS s
    WHERE s.[Level] <= @Required ORDER BY s.[Level];
    SELECT s.[Level], u.UserId FROM purch.fn_ApprovalSteps(@CompanyId, @DocumentType, @CostCenter) AS s
    JOIN purch.PurchaseApprovalRuleUser AS u ON u.RuleId = s.RuleId WHERE s.[Level] <= @Required ORDER BY s.[Level], u.UserId;
END;
