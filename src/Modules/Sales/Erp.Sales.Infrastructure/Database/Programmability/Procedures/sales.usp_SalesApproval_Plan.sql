CREATE OR ALTER PROCEDURE sales.usp_SalesApproval_Plan
    @CompanyId    int,
    @UserId       int,
    @DocumentType tinyint,
    @NetAmountRon decimal(19,4),
    @ExtraDays    smallint
AS
BEGIN
    -- Planul aprobarii pe valoare (02.03, V3 3.8; V2 3.9): regulile active de tip 2 ale firmei pentru oferte (1) sau comenzi (2). Fara reguli, fara aprobare.
    -- Autorul nu cere aprobare cand o regula a unuia dintre rolurile lui din firma acopera si valoarea, si zilele de plata peste conditiile clientului;
    -- administratorul (rolul ADMIN sau utilizatorul de sistem) nu cere aprobare. Altfel nivelul cerut este cel mai mic nivel (de la 1) cu o regula care acopera documentul, iar daca nicio regula
    -- nu-l acopera, cel mai mare nivel definit. RequiredLevel NULL = fara aprobare. ApproverLevel = cel mai mare nivel al utilizatorului (aprobarea lui); si setarile aprobarii ale firmei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Mine TABLE (RoleId int PRIMARY KEY);
    INSERT INTO @Mine (RoleId) SELECT DISTINCT RoleId FROM core.fn_AssignmentScope(@UserId) WHERE CompanyId = @CompanyId;

    DECLARE @Rules TABLE ([Level] tinyint, RoleId int, Covers bit);
    INSERT INTO @Rules ([Level], RoleId, Covers)
    SELECT r.[Level], r.RoleId,
           CASE WHEN (r.MaxNetAmountRon IS NULL OR r.MaxNetAmountRon >= @NetAmountRon) AND (r.MaxExtraPaymentDays IS NULL OR r.MaxExtraPaymentDays >= @ExtraDays)
                THEN 1 ELSE 0 END
    FROM sales.SalesApprovalRule AS r
    WHERE r.CompanyId = @CompanyId AND r.Kind = 2 AND r.IsActive = 1 AND r.AppliesTo IN (@DocumentType, 3);

    DECLARE @IsAdmin bit = CASE WHEN EXISTS (SELECT 1 FROM @Mine AS m JOIN core.Role AS r ON r.Id = m.RoleId WHERE r.Code = N'ADMIN')
                                     OR EXISTS (SELECT 1 FROM core.[User] AS u WHERE u.Id = @UserId AND u.IsSystem = 1) THEN 1 ELSE 0 END;
    DECLARE @Required tinyint = NULL;
    IF EXISTS (SELECT 1 FROM @Rules) AND @IsAdmin = 0
       AND NOT EXISTS (SELECT 1 FROM @Rules AS r JOIN @Mine AS m ON m.RoleId = r.RoleId WHERE r.Covers = 1)
    BEGIN
        SET @Required = ISNULL((SELECT MIN([Level]) FROM @Rules WHERE Covers = 1 AND [Level] > 0), (SELECT MAX([Level]) FROM @Rules));
        IF @Required < 1 SET @Required = 1;
    END;

    SELECT @Required AS RequiredLevel, s.OrderValueApproval, s.ReapprovalTolerancePct,
           CASE WHEN @IsAdmin = 1 THEN CAST(3 AS tinyint) ELSE (SELECT MAX(r.[Level]) FROM @Rules AS r JOIN @Mine AS m ON m.RoleId = r.RoleId) END AS ApproverLevel,
           -- Nivelul de aprobator al exceptiilor de pret (reguli de tip 1, V2 3.9).
           CASE WHEN @IsAdmin = 1 THEN CAST(3 AS tinyint)
                ELSE (SELECT MAX(p.[Level]) FROM sales.SalesApprovalRule AS p JOIN @Mine AS m ON m.RoleId = p.RoleId
                      WHERE p.CompanyId = @CompanyId AND p.Kind = 1 AND p.IsActive = 1 AND p.AppliesTo IN (@DocumentType, 3)) END AS PriceApproverLevel
    FROM sales.SalesSettings AS s WHERE s.CompanyId = @CompanyId;
END;