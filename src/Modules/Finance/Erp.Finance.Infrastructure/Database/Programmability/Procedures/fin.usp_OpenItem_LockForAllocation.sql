CREATE OR ALTER PROCEDURE fin.usp_OpenItem_LockForAllocation
    @CompanyId int,
    @Ids       nvarchar(max)
AS
BEGIN
    -- Partidele unui lot de alocari, blocate in ordinea Id-urilor (SP-16) in tranzactia apelantului, cele ale unei note de credit pe mai multe facturi impreuna
    -- cu celelalte parti ale ei (fin.fn_OpenItem_Parts, R160; partile necerute numai se blocheaza, nu apar in rezultat), cu restul si valoarea lui contabila in
    -- lei, pentru calculul diferentelor de curs (F4 4.1), HasVatRates (partida are TVA la incasare pe cote, F3 3.7, R207) si regula de curs incrucisat din
    -- profilul partenerului efectiv (F4 3.3; N5.6; pana il trece consumatorul Finantelor, din al celui unit, R159). Al doilea set:
    -- rularile validate care au reevaluat partidele (F4 4.6), cu partea aplicata valorii contabile si restul in valuta pe care s-a aplicat
    -- (restul de la sfarsitul lunii minus platile de dupa, corectate la validare). Cifrele (SP-29): FxRevaluationRun.Status 2 = validata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Requested TABLE (Id bigint PRIMARY KEY);
    INSERT INTO @Requested (Id) SELECT DISTINCT CAST(j.value AS bigint) FROM OPENJSON(@Ids) AS j;
    DECLARE @Parts TABLE (Id bigint PRIMARY KEY);
    INSERT INTO @Parts (Id) SELECT DISTINCT p.Id FROM @Requested AS r CROSS APPLY fin.fn_OpenItem_Parts(@CompanyId, r.Id) AS p;
    DECLARE @Locked TABLE (Id bigint PRIMARY KEY);
    INSERT INTO @Locked (Id)
    SELECT o.Id FROM @Parts AS p JOIN fin.OpenItem AS o WITH (UPDLOCK, ROWLOCK, FORCESEEK (PK_OpenItem (Id))) ON o.Id = p.Id ORDER BY o.Id;

    SELECT o.Id, o.PartnerId, o.Role, o.Kind, o.CurrencyCode, o.ExchangeRate, o.OpenAmount, o.OpenAmountRon, o.DocumentDate,
        CASE WHEN p.Id IS NULL THEN mp.CrossCurrencyRule ELSE p.CrossCurrencyRule END AS CrossCurrencyRule,
        CASE WHEN p.Id IS NULL THEN mp.CrossCurrencyMarkupPercent ELSE p.CrossCurrencyMarkupPercent END AS CrossCurrencyMarkupPercent,
        o.IndexCurrencyCode, o.IndexedOpenAmount, CASE WHEN o.IndexedAmount IS NULL THEN NULL ELSE ROUND(o.Amount / o.IndexedAmount, 6) END AS IndexRate,
        CAST(CASE WHEN o.IsVatOnCollection = 1 AND EXISTS (SELECT 1 FROM fin.OpenItemVat AS v WHERE v.OpenItemId = o.Id) THEN 1 ELSE 0 END AS bit) AS HasVatRates
    FROM @Requested AS r
    JOIN fin.OpenItem AS o ON o.Id = r.Id
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
    LEFT JOIN fin.PartnerFinanceProfile AS p ON p.CompanyId = o.CompanyId AND p.PartnerId = COALESCE(e.EffectivePartnerId, o.PartnerId) AND p.Role = o.Role
    LEFT JOIN fin.fn_MergedPartnerProfile(@CompanyId) AS mp ON mp.PartnerId = COALESCE(e.EffectivePartnerId, o.PartnerId) AND mp.Role = o.Role
    WHERE o.CompanyId = @CompanyId
    ORDER BY o.Id;

    SELECT l.OpenItemId, l.RunId, r.RevaluationDate, l.AppliedDifferenceRon,
        ABS(l.ForeignAmount) - ISNULL((SELECT SUM(x.ForeignAmount) FROM fin.FxDifference AS x
                                       WHERE x.RevaluationRunId = l.RunId AND x.OpenItemId = l.OpenItemId AND x.AllocationId IS NOT NULL), 0) AS AppliedOn
    FROM fin.FxRevaluationLine AS l
    JOIN fin.FxRevaluationRun AS r ON r.Id = l.RunId AND r.Status = 2 AND r.CompanyId = @CompanyId
    WHERE l.IsCorrection = 0 AND l.AppliedDifferenceRon <> 0 AND l.OpenItemId IN (SELECT Id FROM @Requested)
    ORDER BY l.OpenItemId, r.RevaluationDate;
END;
