CREATE OR ALTER PROCEDURE purch.usp_PurchaseApprovalRule_Save
    @CompanyId    int,
    @DocumentType varchar(40),
    @Rules        nvarchar(max),
    @ActorId      int
AS
BEGIN
    -- Inlocuieste setul de reguli de aprobare ale unui tip de document din firma (02.04, A2 3.2; ecranul a2-06). @Rules = tablou JSON de reguli
    -- {Level, ThresholdRon, Basis, CostCenterId, ApproverKind, ApproverRoleId, MinApprovers, UserIds: [..]}; fara reguli, documentele se aproba automat.
    -- O regula schimbata nu afecteaza nivelul cerut al documentelor deja trimise. Reguli generale (fara centru de cost) cu niveluri lipsa la mijloc sau cu
    -- praguri necrescatoare, aprobator lipsa, MinApprovers mai mare decat lista, nivel in afara 1–3 sau doua reguli pe acelasi nivel si centru de cost: 53106.
    -- Rol, utilizator sau centru de cost inexistente: 53015.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @DocumentType NOT IN ('PurchaseRequest', 'PurchaseOrder', 'SupplierInvoice', 'SupplierInvoiceDifference')
        THROW 53016, N'Tipul de document nu are reguli de aprobare.', 1;

    CREATE TABLE #Rules (Ord int NOT NULL PRIMARY KEY, [Level] tinyint NULL, ThresholdRon decimal(19,4) NULL, Basis tinyint NOT NULL, CostCenterId int NULL,
        ApproverKind tinyint NULL, ApproverRoleId int NULL, MinApprovers tinyint NOT NULL, UserIds nvarchar(max) NULL);
    INSERT INTO #Rules
    SELECT CAST(r.[key] AS int), x.[Level], x.ThresholdRon, ISNULL(x.Basis, 1), x.CostCenterId, x.ApproverKind, x.ApproverRoleId, ISNULL(x.MinApprovers, 1), x.UserIds
    FROM OPENJSON(ISNULL(@Rules, N'[]')) AS r
    CROSS APPLY OPENJSON(r.value) WITH ([Level] tinyint '$.Level', ThresholdRon decimal(19,4) '$.ThresholdRon', Basis tinyint '$.Basis', CostCenterId int '$.CostCenterId',
        ApproverKind tinyint '$.ApproverKind', ApproverRoleId int '$.ApproverRoleId', MinApprovers tinyint '$.MinApprovers', UserIds nvarchar(max) '$.UserIds' AS JSON) AS x;

    IF EXISTS (SELECT 1 FROM #Rules WHERE [Level] IS NULL OR [Level] NOT BETWEEN 1 AND 3 OR ThresholdRon IS NULL OR ThresholdRon < 0 OR Basis NOT IN (1, 2)
                                       OR ApproverKind IS NULL OR ApproverKind NOT IN (1, 2, 3) OR MinApprovers < 1)
        THROW 53106, N'O regulă are nivel, prag, bază, aprobator sau număr de aprobatori nevalide.', 1;
    IF EXISTS (SELECT 1 FROM #Rules GROUP BY [Level], ISNULL(CostCenterId, 0) HAVING COUNT(*) > 1)
        THROW 53106, N'Există două reguli pe același nivel și același centru de cost.', 1;
    IF EXISTS (SELECT 1 FROM #Rules WHERE ApproverKind = 1 AND ApproverRoleId IS NULL)
        THROW 53106, N'O regulă cu aprobator rol nu are rolul ales.', 1;
    IF EXISTS (SELECT 1 FROM #Rules WHERE ApproverRoleId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Role WHERE Id = ApproverRoleId))
        THROW 53015, N'Un rol de aprobare nu există.', 1;
    IF EXISTS (SELECT 1 FROM #Rules AS r WHERE r.CostCenterId IS NOT NULL AND NOT EXISTS
                  (SELECT 1 FROM core.DimensionValue AS d WHERE d.Id = r.CostCenterId AND d.CompanyId = @CompanyId AND d.DimensionType = 'COST_CENTER'))
        THROW 53015, N'Un centru de cost al unei reguli nu există în firmă.', 1;

    CREATE TABLE #Users (Ord int NOT NULL, UserId int NOT NULL, PRIMARY KEY (Ord, UserId));
    INSERT INTO #Users (Ord, UserId)
    SELECT DISTINCT r.Ord, TRY_CAST(u.[value] AS int) FROM #Rules AS r CROSS APPLY OPENJSON(ISNULL(r.UserIds, N'[]')) AS u WHERE TRY_CAST(u.[value] AS int) IS NOT NULL;
    IF EXISTS (SELECT 1 FROM #Users AS u WHERE NOT EXISTS (SELECT 1 FROM core.[User] WHERE Id = u.UserId AND IsActive = 1))
        THROW 53015, N'Un utilizator aprobator nu există sau este inactiv.', 1;
    IF EXISTS (SELECT 1 FROM #Rules AS r WHERE r.ApproverKind = 2 AND (SELECT COUNT(*) FROM #Users AS u WHERE u.Ord = r.Ord) < r.MinApprovers)
        THROW 53106, N'O regulă cere mai mulți aprobatori decât lista ei.', 1;

    -- Regulile generale: niveluri consecutive de la 1, praguri strict crescatoare.
    IF EXISTS (SELECT 1 FROM #Rules WHERE CostCenterId IS NULL) AND EXISTS (
        SELECT 1 FROM #Rules AS r WHERE r.CostCenterId IS NULL AND r.[Level] > 1
          AND NOT EXISTS (SELECT 1 FROM #Rules AS p WHERE p.CostCenterId IS NULL AND p.[Level] = r.[Level] - 1))
        THROW 53106, N'Nivelurile regulilor generale trebuie să fie consecutive, începând de la 1.', 1;
    IF EXISTS (SELECT 1 FROM #Rules AS a JOIN #Rules AS b ON b.CostCenterId IS NULL AND a.CostCenterId IS NULL AND b.[Level] = a.[Level] + 1 WHERE b.ThresholdRon <= a.ThresholdRon)
        THROW 53106, N'Pragurile regulilor generale trebuie să crească odată cu nivelul.', 1;
    IF EXISTS (SELECT 1 FROM #Rules WHERE CostCenterId IS NOT NULL) AND NOT EXISTS (SELECT 1 FROM #Rules WHERE CostCenterId IS NULL AND [Level] = 1)
        THROW 53106, N'Regulile unui centru de cost cer și regula generală a nivelului 1.', 1;

    DELETE FROM purch.PurchaseApprovalRule WHERE CompanyId = @CompanyId AND DocumentType = @DocumentType;

    DECLARE @Created TABLE (RuleId int NOT NULL, Ord int NOT NULL);
    MERGE purch.PurchaseApprovalRule AS t
    USING #Rules AS s ON 1 = 0
    WHEN NOT MATCHED THEN
        INSERT (CompanyId, DocumentType, [Level], ThresholdRon, Basis, CostCenterId, ApproverKind, ApproverRoleId, MinApprovers, IsActive, CreatedBy)
        VALUES (@CompanyId, @DocumentType, s.[Level], s.ThresholdRon, s.Basis, s.CostCenterId, s.ApproverKind, CASE WHEN s.ApproverKind = 1 THEN s.ApproverRoleId END,
                s.MinApprovers, 1, @ActorId)
    OUTPUT inserted.Id, s.Ord INTO @Created (RuleId, Ord);

    INSERT INTO purch.PurchaseApprovalRuleUser (RuleId, UserId)
    SELECT c.RuleId, u.UserId FROM #Users AS u JOIN @Created AS c ON c.Ord = u.Ord JOIN #Rules AS r ON r.Ord = u.Ord AND r.ApproverKind = 2;

    SELECT COUNT(*) AS RuleCount FROM purch.PurchaseApprovalRule WHERE CompanyId = @CompanyId AND DocumentType = @DocumentType;
END;
