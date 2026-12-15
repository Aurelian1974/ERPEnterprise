CREATE OR ALTER PROCEDURE sales.usp_DiscountRule_Candidates
    @CompanyId         int,
    @UserId            int,
    @PartnerId         int,
    @DeliveryPointId   int = NULL,
    @DocumentType      tinyint,
    @TransactionTypeId int = NULL,
    @PriceListId       int = NULL,
    @PriceDate         date,
    @PaymentMethodId   int = NULL,
    @SalesAgentId      int = NULL,
    @Lines             sales.DiscountLineList READONLY
AS
BEGIN
    -- Datele motorului de pret pentru discounturi si verificari (02.03, V2 3.6–3.9), intr-un singur apel (V2-A16):
    --   1. setarile de pret ale firmei si plafonul autorului: al agentului (SalesAgent.MaxDiscountPct al utilizatorului), altfel cel mai mare plafon de
    --      nivel 0 al rolurilor lui (reguli de tip 1); fara nicio regula de tip 1 in firma si fara plafon de agent, fara plafon. Administratorul nu cere aprobare.
    --   2. nivelurile de aprobare 1–3 (cele mai permisive limite ale fiecarui nivel);
    --   3. regulile active la data pretului, pe felul documentului (biti: 1 oferta, 2 comanda, 4 proforma, 8 factura fara sursa, 16 factura cu livrare),
    --      pe modalitatea de plata si pe conditiile clientului: in acelasi tip oricare (SAU), intre tipuri toate (SI), o excludere castiga; UserCanAdd =
    --      rolul utilizatorului e in lista regulii optionale;
    --   4. pragurile regulilor; 5. perechile (regula, linie) ale caror articole indeplinesc conditiile pe articol (9 varianta, 10 model, 13 grupa cu subgrupe).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Bit tinyint = CASE @DocumentType WHEN 1 THEN 1 WHEN 2 THEN 2 WHEN 3 THEN 4 WHEN 6 THEN 8 ELSE 0 END;
    DECLARE @Mine TABLE (RoleId int PRIMARY KEY);
    INSERT INTO @Mine (RoleId) SELECT DISTINCT RoleId FROM core.fn_AssignmentScope(@UserId) WHERE CompanyId = @CompanyId;
    DECLARE @IsAdmin bit = CASE WHEN EXISTS (SELECT 1 FROM @Mine AS m JOIN core.Role AS r ON r.Id = m.RoleId WHERE r.Code = N'ADMIN')
                                     OR EXISTS (SELECT 1 FROM core.[User] AS u WHERE u.Id = @UserId AND u.IsSystem = 1) THEN 1 ELSE 0 END;

    DECLARE @AgentCap decimal(9,4) = (SELECT TOP (1) a.MaxDiscountPct FROM sales.SalesAgent AS a WHERE a.CompanyId = @CompanyId AND a.UserId = @UserId AND a.IsActive = 1);
    DECLARE @HasRules bit = CASE WHEN EXISTS (SELECT 1 FROM sales.SalesApprovalRule WHERE CompanyId = @CompanyId AND Kind = 1 AND IsActive = 1) THEN 1 ELSE 0 END;
    DECLARE @RoleRules int, @RoleUnlimited int, @RoleCap decimal(9,4);
    SELECT @RoleRules = COUNT(*), @RoleUnlimited = SUM(CASE WHEN r.MaxManualDiscountPct IS NULL THEN 1 ELSE 0 END), @RoleCap = MAX(r.MaxManualDiscountPct)
    FROM sales.SalesApprovalRule AS r JOIN @Mine AS m ON m.RoleId = r.RoleId
    WHERE r.CompanyId = @CompanyId AND r.Kind = 1 AND r.IsActive = 1 AND r.[Level] = 0;

    SELECT s.LineDiscountCombination, s.PromotionsExclusive, s.DefaultDiscountPresentation, s.MaxTotalDiscountPct, s.MinMarginPct, s.BelowMarginAction,
           s.BelowCostAction, @IsAdmin AS AuthorIsAdmin,
           CASE WHEN @AgentCap IS NOT NULL THEN @AgentCap
                WHEN @HasRules = 0 THEN NULL
                WHEN @RoleRules = 0 THEN CAST(0 AS decimal(9,4))
                WHEN @RoleUnlimited > 0 THEN NULL
                ELSE @RoleCap END AS AuthorManualCapPct
    FROM sales.SalesSettings AS s WHERE s.CompanyId = @CompanyId;

    SELECT r.[Level],
           CASE WHEN COUNT(*) > COUNT(r.MaxManualDiscountPct) THEN NULL ELSE MAX(r.MaxManualDiscountPct) END AS MaxManualDiscountPct,
           CASE WHEN COUNT(*) > COUNT(r.MaxTotalDiscountPct) THEN NULL ELSE MAX(r.MaxTotalDiscountPct) END AS MaxTotalDiscountPct,
           CASE WHEN COUNT(*) > COUNT(r.MinMarginPct) THEN NULL ELSE MIN(r.MinMarginPct) END AS MinMarginPct,
           CAST(MAX(CASE WHEN r.AllowBelowCost = 1 THEN 1 ELSE 0 END) AS bit) AS AllowBelowCost
    FROM sales.SalesApprovalRule AS r
    WHERE r.CompanyId = @CompanyId AND r.Kind = 1 AND r.IsActive = 1 AND r.[Level] >= 1 AND (@Bit NOT IN (1, 2) OR r.AppliesTo IN (@Bit, 3))
    GROUP BY r.[Level]
    ORDER BY r.[Level];

    -- Valorile clientului pentru conditii.
    DECLARE @GroupId int, @ChannelId int, @ZoneId int, @AgentId int = @SalesAgentId;
    SELECT @GroupId = t.CustomerGroupId, @ChannelId = t.SalesChannelId, @ZoneId = t.SalesZoneId, @AgentId = ISNULL(@SalesAgentId, t.SalesAgentId)
    FROM sales.CustomerTerms AS t WHERE t.CompanyId = @CompanyId AND t.PartnerId = @PartnerId;
    IF @DeliveryPointId IS NOT NULL
        SELECT @ZoneId = ISNULL(p.SalesZoneId, @ZoneId) FROM sales.CustomerDeliveryPoint AS p WHERE p.Id = @DeliveryPointId AND p.CompanyId = @CompanyId;

    -- Zona clientului cu zonele-parinte (cel mult 5 niveluri): o conditie pe o zona acopera subzonele ei.
    DECLARE @Zones TABLE (Id int PRIMARY KEY);
    DECLARE @Z int = @ZoneId, @Depth int = 0;
    WHILE @Z IS NOT NULL AND @Depth < 5 AND NOT EXISTS (SELECT 1 FROM @Zones WHERE Id = @Z)
    BEGIN
        INSERT INTO @Zones (Id) VALUES (@Z);
        SELECT @Z = ParentZoneId FROM sales.SalesZone WHERE Id = @Z;
        SET @Depth += 1;
    END;

    DECLARE @Client TABLE (TargetKind tinyint NOT NULL, TargetId int NOT NULL, PRIMARY KEY (TargetKind, TargetId));
    INSERT INTO @Client (TargetKind, TargetId)
    SELECT 1, @PartnerId
    UNION SELECT 2, @GroupId WHERE @GroupId IS NOT NULL
    UNION SELECT 3, @ChannelId WHERE @ChannelId IS NOT NULL
    UNION SELECT 4, Id FROM @Zones
    UNION SELECT 5, @AgentId WHERE @AgentId IS NOT NULL
    UNION SELECT 6, @DeliveryPointId WHERE @DeliveryPointId IS NOT NULL
    UNION SELECT 7, @PriceListId WHERE @PriceListId IS NOT NULL
    UNION SELECT 8, @TransactionTypeId WHERE @TransactionTypeId IS NOT NULL;

    DECLARE @Rules TABLE (Id int PRIMARY KEY);
    INSERT INTO @Rules (Id)
    SELECT r.Id
    FROM sales.DiscountRule AS r
    WHERE r.CompanyId = @CompanyId AND r.[Status] = 2 AND r.ValidFrom <= @PriceDate AND (r.ValidTo IS NULL OR r.ValidTo >= @PriceDate)
      AND (r.DocumentTypes & @Bit) <> 0
      AND (r.PaymentMethodId IS NULL OR r.PaymentMethodId = @PaymentMethodId)
      -- nicio excludere pe client nu se potriveste
      AND NOT EXISTS (SELECT 1 FROM sales.DiscountRuleTarget AS t JOIN @Client AS c ON c.TargetKind = t.TargetKind AND c.TargetId = t.TargetId
                      WHERE t.DiscountRuleId = r.Id AND t.IsExcluded = 1)
      -- fiecare tip de conditie pe client prezent (neexclus) are cel putin o potrivire
      AND NOT EXISTS (SELECT 1 FROM sales.DiscountRuleTarget AS t
                      WHERE t.DiscountRuleId = r.Id AND t.IsExcluded = 0 AND t.TargetKind <= 8
                        AND NOT EXISTS (SELECT 1 FROM sales.DiscountRuleTarget AS t2 JOIN @Client AS c ON c.TargetKind = t2.TargetKind AND c.TargetId = t2.TargetId
                                        WHERE t2.DiscountRuleId = r.Id AND t2.IsExcluded = 0 AND t2.TargetKind = t.TargetKind));

    SELECT r.Id, r.Code, r.Name, r.Kind, r.[Level], r.Calc, r.[Value], r.IsEditable, r.MaxValue, r.TierBasis, r.IsPromotion, r.ExclusiveGroup, r.Priority,
           r.Presentation, r.MinDocumentAmount, r.BuyQty, r.FreeItemVariantId, r.FreeQty, r.MaxFreeQty,
           CAST(CASE WHEN r.Kind = 1 OR @IsAdmin = 1 OR EXISTS (SELECT 1 FROM sales.DiscountRuleRole AS rr JOIN @Mine AS m ON m.RoleId = rr.RoleId WHERE rr.DiscountRuleId = r.Id)
                     THEN 1 ELSE 0 END AS bit) AS UserCanAdd
    FROM sales.DiscountRule AS r JOIN @Rules AS x ON x.Id = r.Id
    ORDER BY r.Priority, r.Id;

    SELECT t.DiscountRuleId, t.Threshold, t.[Value] FROM sales.DiscountRuleTier AS t JOIN @Rules AS x ON x.Id = t.DiscountRuleId ORDER BY t.DiscountRuleId, t.Threshold;

    -- Articolele liniilor: varianta, modelul si grupa cu grupele-parinte (cel mult 5 niveluri).
    DECLARE @Item TABLE (LineKey int NOT NULL, TargetKind tinyint NOT NULL, TargetId int NOT NULL, PRIMARY KEY (LineKey, TargetKind, TargetId));
    INSERT INTO @Item (LineKey, TargetKind, TargetId)
    SELECT l.LineKey, 9, l.ItemVariantId FROM @Lines AS l
    UNION SELECT l.LineKey, 10, v.ItemId FROM @Lines AS l JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    UNION SELECT l.LineKey, 13, g.Id
          FROM @Lines AS l JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId JOIN core.Item AS i ON i.Id = v.ItemId
          LEFT JOIN core.ItemGroup AS g1 ON g1.Id = i.ItemGroupId
          LEFT JOIN core.ItemGroup AS g2 ON g2.Id = g1.ParentId
          LEFT JOIN core.ItemGroup AS g3 ON g3.Id = g2.ParentId
          LEFT JOIN core.ItemGroup AS g4 ON g4.Id = g3.ParentId
          LEFT JOIN core.ItemGroup AS g5 ON g5.Id = g4.ParentId
          CROSS APPLY (VALUES (g1.Id), (g2.Id), (g3.Id), (g4.Id), (g5.Id)) AS g (Id)
          WHERE g.Id IS NOT NULL;

    SELECT x.Id AS DiscountRuleId, l.LineKey
    FROM @Rules AS x CROSS JOIN @Lines AS l
    WHERE NOT EXISTS (SELECT 1 FROM sales.DiscountRuleTarget AS t JOIN @Item AS i ON i.LineKey = l.LineKey AND i.TargetKind = t.TargetKind AND i.TargetId = t.TargetId
                      WHERE t.DiscountRuleId = x.Id AND t.IsExcluded = 1)
      AND (NOT EXISTS (SELECT 1 FROM sales.DiscountRuleTarget AS t WHERE t.DiscountRuleId = x.Id AND t.IsExcluded = 0 AND t.TargetKind >= 9)
           OR EXISTS (SELECT 1 FROM sales.DiscountRuleTarget AS t JOIN @Item AS i ON i.LineKey = l.LineKey AND i.TargetKind = t.TargetKind AND i.TargetId = t.TargetId
                      WHERE t.DiscountRuleId = x.Id AND t.IsExcluded = 0))
    ORDER BY x.Id, l.LineKey;
END;
