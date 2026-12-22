CREATE OR ALTER PROCEDURE fin.usp_AltMapping_Apply
    @EntryId      bigint = NULL,
    @ChartId      int = NULL,
    @CompanyId    int = NULL,
    @PeriodYear   smallint = NULL,
    @PeriodMonth  tinyint = NULL,
    @LineCount    int = NULL OUTPUT,
    @UnmappedCount int = NULL OUTPUT
AS
BEGIN
    -- Maparea liniilor de nota in planurile alternative (C1 4.3, 4.4), pe set: o nota (la validare, in tranzactia ei) sau o luna a unei firme
    -- (recalcularea, pentru un plan). Doar planurile alternative active ale firmei notei; regula din fin.ufn_AltMapping_FindRule (aceeasi ca la
    -- simulator, C1-A9); linia fara regula primeste un rand nemapat (TargetAccountId NULL), ca totalurile sa ramana egale cu planul romanesc
    -- (C1-A7). Tinta procentuala: suma rotunjita pe fiecare tinta, ultima ia restul. Randurile vechi ale acelorasi linii si planuri se rescriu.
    -- Regula se cauta o singura data pe fiecare combinatie distincta de atribute (cont, parte, partener, dimensiuni, moneda, data), nu pe
    -- fiecare linie, ca o luna cu milioane de linii sa se recalculeze in cateva minute (C1-A10). Intoarce (OUTPUT) liniile si liniile nemapate.
    -- Partenerul, tipul si grupa lui sunt ale celui efectiv (N5.6, SP-24); regula poate fi inca pe un partener unit in el.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    CREATE TABLE #AltLines (LineId bigint NOT NULL, ChartId int NOT NULL, CompanyId int NOT NULL, PeriodYear smallint NOT NULL, PeriodMonth tinyint NOT NULL,
        Side tinyint NOT NULL, AmountRon decimal(19,2) NOT NULL, KeyId int NULL, PRIMARY KEY (LineId, ChartId));
    CREATE TABLE #AltKeys (KeyId int IDENTITY(1,1) NOT NULL PRIMARY KEY, ChartId int NOT NULL, CompanyId int NOT NULL,
        AccountCode nvarchar(20) COLLATE DATABASE_DEFAULT NOT NULL, Side tinyint NOT NULL, PartnerKind tinyint NULL, PartnerGroupId int NULL,
        PartnerId int NULL, CostCenterId int NULL, ProjectId int NULL, WarehouseId int NULL, SiteId int NULL, ItemGroupId int NULL,
        CurrencyCode char(3) COLLATE DATABASE_DEFAULT NULL, AccountingDate date NOT NULL, RuleId int NULL);

    CREATE TABLE #AltSource (LineId bigint NOT NULL, ChartId int NOT NULL, CompanyId int NOT NULL, PeriodYear smallint NOT NULL, PeriodMonth tinyint NOT NULL,
        AccountingDate date NOT NULL, AccountCode nvarchar(20) COLLATE DATABASE_DEFAULT NOT NULL, Side tinyint NOT NULL, AmountRon decimal(19,2) NOT NULL,
        PartnerId int NULL, PartnerKind tinyint NULL, PartnerGroupId int NULL, CostCenterId int NULL, ProjectId int NULL, WarehouseId int NULL, SiteId int NULL,
        ItemGroupId int NULL, CurrencyCode char(3) COLLATE DATABASE_DEFAULT NULL);

    -- Doua ramuri cu planuri proprii: nota (la fiecare validare, plan refolosit) si luna (recalcularea, plan compilat pe volumul lunii).
    IF @EntryId IS NOT NULL
        INSERT INTO #AltSource
        SELECT l.Id, c.Id, l.CompanyId, l.PeriodYear, l.PeriodMonth, e.AccountingDate, a.Code, l.Side, l.AmountRon, p.Id, p.PartnerType, p.PartnerGroupId,
            l.CostCenterId, l.ProjectId, l.WarehouseId, l.SiteId, i.ItemGroupId, l.CurrencyCode
        FROM fin.JournalLine AS l
        JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
        JOIN fin.GlAccount AS a ON a.Id = l.AccountId
        JOIN fin.ChartOfAccountsCompany AS cc ON cc.CompanyId = l.CompanyId
        JOIN fin.ChartOfAccounts AS c ON c.Id = cc.ChartId AND c.Kind = 2 AND c.IsActive = 1
        LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = l.PartnerId
        LEFT JOIN core.Partner AS p ON p.Id = COALESCE(pe.EffectivePartnerId, l.PartnerId)
        LEFT JOIN core.Item AS i ON i.Id = l.ItemId
        WHERE l.EntryId = @EntryId AND e.Status >= 2 AND (@ChartId IS NULL OR c.Id = @ChartId);
    ELSE
        INSERT INTO #AltSource
        SELECT l.Id, c.Id, l.CompanyId, l.PeriodYear, l.PeriodMonth, e.AccountingDate, a.Code, l.Side, l.AmountRon, p.Id, p.PartnerType, p.PartnerGroupId,
            l.CostCenterId, l.ProjectId, l.WarehouseId, l.SiteId, i.ItemGroupId, l.CurrencyCode
        FROM fin.JournalLine AS l
        JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
        JOIN fin.GlAccount AS a ON a.Id = l.AccountId
        JOIN fin.ChartOfAccountsCompany AS cc ON cc.CompanyId = l.CompanyId
        JOIN fin.ChartOfAccounts AS c ON c.Id = cc.ChartId AND c.Kind = 2 AND c.IsActive = 1
        LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = l.PartnerId
        LEFT JOIN core.Partner AS p ON p.Id = COALESCE(pe.EffectivePartnerId, l.PartnerId)
        LEFT JOIN core.Item AS i ON i.Id = l.ItemId
        WHERE l.CompanyId = @CompanyId AND l.PeriodYear = @PeriodYear AND l.PeriodMonth = @PeriodMonth AND e.Status >= 2 AND (@ChartId IS NULL OR c.Id = @ChartId)
        OPTION (RECOMPILE);

    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112). La maparea unei note firma nu vine ca parametru: e cea a
    -- liniilor notei (o nota are o singura firma). Fara linii nu se rotunjeste nimic; raman valorile politicii implicite.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    DECLARE @RoundingCompanyId int = ISNULL(@CompanyId, (SELECT TOP (1) s.CompanyId FROM #AltSource AS s));
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@RoundingCompanyId);

    INSERT INTO #AltKeys (ChartId, CompanyId, AccountCode, Side, PartnerKind, PartnerGroupId, PartnerId, CostCenterId, ProjectId, WarehouseId, SiteId,
        ItemGroupId, CurrencyCode, AccountingDate)
    SELECT DISTINCT ChartId, CompanyId, AccountCode, Side, PartnerKind, PartnerGroupId, PartnerId, CostCenterId, ProjectId, WarehouseId, SiteId,
        ItemGroupId, CurrencyCode, AccountingDate
    FROM #AltSource;

    UPDATE k SET RuleId = f.RuleId
    FROM #AltKeys AS k
    CROSS APPLY fin.ufn_AltMapping_FindRule(k.ChartId, k.CompanyId, k.AccountCode, k.Side, k.PartnerKind, k.PartnerGroupId, k.PartnerId, k.CostCenterId,
        k.ProjectId, k.WarehouseId, k.SiteId, k.ItemGroupId, k.CurrencyCode, k.AccountingDate) AS f;

    INSERT INTO #AltLines (LineId, ChartId, CompanyId, PeriodYear, PeriodMonth, Side, AmountRon, KeyId)
    SELECT s.LineId, s.ChartId, s.CompanyId, s.PeriodYear, s.PeriodMonth, s.Side, s.AmountRon, k.KeyId
    FROM #AltSource AS s
    JOIN #AltKeys AS k ON k.ChartId = s.ChartId AND k.CompanyId = s.CompanyId AND k.AccountCode = s.AccountCode AND k.Side = s.Side
        AND k.AccountingDate = s.AccountingDate
        AND EXISTS (SELECT k.PartnerKind, k.PartnerGroupId, k.PartnerId, k.CostCenterId, k.ProjectId, k.WarehouseId, k.SiteId, k.ItemGroupId, k.CurrencyCode
                    INTERSECT
                    SELECT s.PartnerKind, s.PartnerGroupId, s.PartnerId, s.CostCenterId, s.ProjectId, s.WarehouseId, s.SiteId, s.ItemGroupId, s.CurrencyCode);

    DELETE m FROM fin.JournalLineAltAccount AS m JOIN #AltLines AS x ON x.LineId = m.JournalLineId AND x.ChartId = m.ChartId;

    INSERT INTO fin.JournalLineAltAccount (JournalLineId, ChartId, CompanyId, PeriodYear, PeriodMonth, Side, TargetAccountId, RuleId, PercentShare, AmountRon)
    SELECT s.LineId, s.ChartId, s.CompanyId, s.PeriodYear, s.PeriodMonth, s.Side, s.TargetAccountId, s.RuleId, s.PercentShare,
        CASE WHEN s.TargetAccountId IS NULL THEN s.AmountRon
             WHEN s.LastTarget = 1 THEN s.AmountRon - (SUM(s.Rounded) OVER (PARTITION BY s.LineId, s.ChartId) - s.Rounded)
             ELSE s.Rounded END
    FROM (
        SELECT x.LineId, x.ChartId, x.CompanyId, x.PeriodYear, x.PeriodMonth, x.Side, x.AmountRon, k.RuleId, t.TargetAccountId, t.PercentShare,
            (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(x.AmountRon * ISNULL(t.PercentShare, 100) / 100, @AmountDecimals, @RoundingMode) AS rnd) AS Rounded,
            ROW_NUMBER() OVER (PARTITION BY x.LineId, x.ChartId ORDER BY t.SortOrder DESC) AS LastTarget
        FROM #AltLines AS x
        JOIN #AltKeys AS k ON k.KeyId = x.KeyId
        LEFT JOIN fin.AccountMappingTarget AS t ON t.RuleId = k.RuleId) AS s;

    SET @LineCount = (SELECT COUNT(*) FROM #AltLines);
    SET @UnmappedCount = (SELECT COUNT(*) FROM #AltLines AS x JOIN #AltKeys AS k ON k.KeyId = x.KeyId
                          WHERE k.RuleId IS NULL OR NOT EXISTS (SELECT 1 FROM fin.AccountMappingTarget AS t WHERE t.RuleId = k.RuleId));
END;
