CREATE OR ALTER PROCEDURE sales.usp_Credit_ApprovalPlan
    @CompanyId    int,
    @UserId       int,
    @NetAmountRon decimal(19,4)
AS
BEGIN
    -- Planul aprobarii unei note de credit (02.03, V6 3.8): regulile active de tip 3 ale firmei, dupa valoarea neta absoluta a notei. Fara reguli, fara
    -- aprobare. Autorul nu cere aprobare cand o regula a unuia dintre rolurile lui acopera valoarea; administratorul nu cere aprobare. Altfel nivelul cerut
    -- este cel mai mic nivel (de la 1) care acopera nota sau, daca niciunul, cel mai mare nivel definit. RequiredLevel NULL = fara aprobare;
    -- ApproverLevel = cel mai mare nivel al utilizatorului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Mine TABLE (RoleId int PRIMARY KEY);
    INSERT INTO @Mine (RoleId) SELECT DISTINCT RoleId FROM core.fn_AssignmentScope(@UserId) WHERE CompanyId = @CompanyId;

    DECLARE @Rules TABLE ([Level] tinyint, RoleId int, Covers bit);
    INSERT INTO @Rules ([Level], RoleId, Covers)
    SELECT r.[Level], r.RoleId, CASE WHEN r.MaxNetAmountRon IS NULL OR r.MaxNetAmountRon >= ABS(@NetAmountRon) THEN 1 ELSE 0 END
    FROM sales.SalesApprovalRule AS r WHERE r.CompanyId = @CompanyId AND r.Kind = 3 AND r.IsActive = 1;

    DECLARE @IsAdmin bit = CASE WHEN EXISTS (SELECT 1 FROM @Mine AS m JOIN core.Role AS r ON r.Id = m.RoleId WHERE r.Code = N'ADMIN')
                                     OR EXISTS (SELECT 1 FROM core.[User] AS u WHERE u.Id = @UserId AND u.IsSystem = 1) THEN 1 ELSE 0 END;
    DECLARE @Required tinyint = NULL;
    IF EXISTS (SELECT 1 FROM @Rules) AND @IsAdmin = 0
       AND NOT EXISTS (SELECT 1 FROM @Rules AS r JOIN @Mine AS m ON m.RoleId = r.RoleId WHERE r.Covers = 1)
    BEGIN
        SET @Required = ISNULL((SELECT MIN([Level]) FROM @Rules WHERE Covers = 1 AND [Level] > 0), (SELECT MAX([Level]) FROM @Rules));
        IF @Required < 1 SET @Required = 1;
    END;

    SELECT @Required AS RequiredLevel,
           CASE WHEN @IsAdmin = 1 THEN CAST(3 AS tinyint) ELSE (SELECT MAX(r.[Level]) FROM @Rules AS r JOIN @Mine AS m ON m.RoleId = r.RoleId) END AS ApproverLevel;
END;
