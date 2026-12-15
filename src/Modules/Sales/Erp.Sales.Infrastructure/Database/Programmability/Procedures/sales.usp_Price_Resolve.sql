CREATE OR ALTER PROCEDURE sales.usp_Price_Resolve
    @CompanyId   int,
    @PriceListId int,
    @Lines       sales.PriceRequestLineList READONLY
AS
BEGIN
    -- Pretul de lista al liniilor unui document (02.03, V2 3.4 pasii 2–4), intr-un singur apel. Lantul listei (lista si cel mult 3 parinti) se citeste o
    -- data, fara CTE recursiv. Pe fiecare linie: cantitatea in UM de baza (factorul din articol, apoi din setul lui; UM de baza = 1), apoi, in lista cea mai
    -- apropiata care are o linie aplicabila la data pretului, tinta cea mai specifica (varianta inaintea modelului), pragul cel mai mare <= cantitate si
    -- linia temporara inaintea celei permanente. Lista in afara perioadei ei nu da pret. Procedura nu rotunjeste si nu converteste: intoarce pretul brut,
    -- adancimea si cota de TVA a variantei la data pretului; ajustarile, rotunjirea, TVA-ul, UM-ul si cursul le aplica IPriceEngine.
    -- Setul 1: liniile; setul 2: lantul (adancimea 0 = lista documentului). Lista lipsa: 52020.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM sales.PriceList WHERE Id = @PriceListId AND CompanyId = @CompanyId)
        THROW 52020, N'Lista de prețuri nu există în firmă.', 1;

    DECLARE @Chain TABLE (Depth tinyint NOT NULL PRIMARY KEY, PriceListId int NOT NULL);
    INSERT INTO @Chain (Depth, PriceListId)
    SELECT d.Depth, d.PriceListId
    FROM sales.PriceList AS l0
    LEFT JOIN sales.PriceList AS l1 ON l1.Id = l0.ParentPriceListId
    LEFT JOIN sales.PriceList AS l2 ON l2.Id = l1.ParentPriceListId
    LEFT JOIN sales.PriceList AS l3 ON l3.Id = l2.ParentPriceListId
    CROSS APPLY (VALUES (CAST(0 AS tinyint), l0.Id), (1, l1.Id), (2, l2.Id), (3, l3.Id)) AS d (Depth, PriceListId)
    WHERE l0.Id = @PriceListId AND d.PriceListId IS NOT NULL;

    SELECT r.LineKey, v.ItemId, f.Factor AS UomFactor, r.Qty * f.Factor AS BaseQty, vat.[Percent] AS VatPercent,
           hit.PriceListLineId, hit.Depth, hit.TargetKind, hit.Price, hit.MinPrice
    FROM @Lines AS r
    LEFT JOIN core.ItemVariant AS v ON v.Id = r.ItemVariantId
    LEFT JOIN core.Item AS i ON i.Id = v.ItemId
    OUTER APPLY (
        SELECT CASE WHEN r.UomId IS NULL OR r.UomId = i.BaseUomId THEN CAST(1 AS decimal(19,6))
                    ELSE COALESCE((SELECT TOP (1) iu.FactorToBase FROM core.ItemUom AS iu WHERE iu.ItemId = i.Id AND iu.UomId = r.UomId),
                                  (SELECT TOP (1) sl.FactorToBase FROM core.UomSetLine AS sl WHERE sl.UomSetId = i.UomSetId AND sl.UomId = r.UomId)) END AS Factor
    ) AS f
    OUTER APPLY (
        SELECT TOP (1) cur.[Percent]
        FROM core.VatRate AS def
        JOIN core.VatRate AS cur ON cur.Code = def.Code AND cur.ValidFrom <= r.PriceDate AND (cur.ValidTo IS NULL OR cur.ValidTo >= r.PriceDate)
        WHERE def.Id = i.DefaultVatRateId
        ORDER BY cur.ValidFrom DESC
    ) AS vat
    OUTER APPLY (
        SELECT TOP (1) x.Id AS PriceListLineId, c.Depth, x.TargetKind, x.Price, x.MinPrice
        FROM @Chain AS c
        JOIN sales.PriceList AS l ON l.Id = c.PriceListId AND l.ValidFrom <= r.PriceDate AND (l.ValidTo IS NULL OR l.ValidTo >= r.PriceDate)
        JOIN sales.PriceListLine AS x ON x.PriceListId = c.PriceListId
        WHERE (x.ItemVariantId = r.ItemVariantId OR (x.ItemVariantId IS NULL AND x.ItemId = v.ItemId))
          AND x.ValidFrom <= r.PriceDate AND (x.ValidTo IS NULL OR x.ValidTo >= r.PriceDate)
          AND x.MinQty <= r.Qty * ISNULL(f.Factor, 1)
        ORDER BY c.Depth, x.TargetKind, x.MinQty DESC, x.IsTemporary DESC, x.ValidFrom DESC
    ) AS hit;

    SELECT c.Depth, l.Id AS PriceListId, l.Code, l.CurrencyCode, l.PricesIncludeVat, l.ParentAdjustPct, pp.PricePrecision,
           rr.Step AS RoundingStep, rr.Ending AS RoundingEnding, rr.Direction AS RoundingDirection
    FROM @Chain AS c
    JOIN sales.PriceList AS l ON l.Id = c.PriceListId
    LEFT JOIN core.PrecisionPolicy AS pp ON pp.Id = l.PrecisionPolicyId
    LEFT JOIN sales.PriceRoundingRule AS rr ON rr.Id = l.RoundingRuleId
    ORDER BY c.Depth;
END;
