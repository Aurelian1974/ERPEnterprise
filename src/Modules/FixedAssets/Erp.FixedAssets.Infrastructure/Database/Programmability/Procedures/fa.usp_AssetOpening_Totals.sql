CREATE OR ALTER PROCEDURE fa.usp_AssetOpening_Totals
    @CompanyId    int,
    @OpeningDate  date
AS
BEGIN
    -- Verificarea OPENING_ASSETS (02.15 M2 3.8): totalurile preluarii initiale pe grupa, pe regimul contabil, din intrarile MFI-INI cu data de deschidere,
    -- ciorne (inainte de validare) si validate: valoarea de intrare, amortizarea anterioara, deprecierea si rezerva din reevaluare, cu conturile grupei.
    -- Toate grupele de mijloace fixe ale firmei (fara investitii si obiecte de inventar) apar, si cele fara fise preluate, ca un sold fara fise sa iasa la
    -- diferente. Aplicatia compara totalurile cu soldurile balantei la sfarsitul zilei de deschidere (IBalanceQuery).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH Opening AS (
        SELECT a.AssetGroupId, COUNT(*) AS AssetCount, SUM(CASE WHEN i.Status = 1 THEN 1 ELSE 0 END) AS DraftCount,
               SUM(COALESCE(b.OpeningGrossValue, l.IntakeValue + l.NonDeductibleVat + l.AdditionalCost)) AS GrossValue,
               SUM(b.PriorAccumulatedDepreciation) AS Depreciation, SUM(b.OpeningImpairment) AS Impairment,
               SUM(b.OpeningRevaluationReserve) AS RevaluationReserve
        FROM fa.AssetIntake AS i
        JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId AND t.Behavior = 'Intake.OpeningBalance'
        JOIN fa.AssetIntakeLine AS l ON l.AssetIntakeId = i.Id
        JOIN fa.Asset AS a ON a.Id = l.AssetId
        JOIN fa.AssetBook AS b ON b.AssetId = l.AssetId AND b.BookCode = 'BOOK'
        WHERE i.CompanyId = @CompanyId AND i.DocumentDate = @OpeningDate AND i.Status IN (1, 2)
        GROUP BY a.AssetGroupId)
    SELECT g.Id AS AssetGroupId, g.Code AS AssetGroupCode, g.AssetAccountCode, g.DepreciationAccountCode, g.ImpairmentAccountCode,
           g.RevaluationReserveAccountCode, ISNULL(o.AssetCount, 0) AS AssetCount, ISNULL(o.DraftCount, 0) AS DraftCount,
           ISNULL(o.GrossValue, 0) AS GrossValue, ISNULL(o.Depreciation, 0) AS Depreciation, ISNULL(o.Impairment, 0) AS Impairment,
           ISNULL(o.RevaluationReserve, 0) AS RevaluationReserve
    FROM fa.AssetGroup AS g
    LEFT JOIN Opening AS o ON o.AssetGroupId = g.Id
    WHERE g.CompanyId = @CompanyId AND g.Nature IN (1, 2, 3) AND (g.IsActive = 1 OR o.AssetGroupId IS NOT NULL)
    ORDER BY g.Code;
END;
