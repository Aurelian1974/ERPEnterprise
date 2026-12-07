CREATE OR ALTER PROCEDURE fin.usp_FxOutflow_Reverse
    @CompanyId  int,
    @LineId     bigint,
    @Today      date,
    @UserId     int
AS
BEGIN
    -- Desfacerea validarii unei linii de iesire din cont in valuta (F4 3.4): diferentele de iesire ale partilor ei se scriu inverse, cu data desfacerii
    -- (valoarea contabila a contului revine). Fara efect cand optiunea n-a fost pornita la validare. Intoarce randurile scrise.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @FxOut TABLE (Id bigint);
    INSERT INTO fin.FxDifference (CompanyId, DifferenceDate, Source, BankStatementLinePartId, CurrencyCode, ForeignAmount, CarryingAmountRon,
        SettlementAmountRon, DifferenceRon, GlAccountCode, IsReversal, ReversalOfId, CreatedBy)
    OUTPUT inserted.Id INTO @FxOut (Id)
    SELECT x.CompanyId, @Today, x.Source, x.BankStatementLinePartId, x.CurrencyCode, -x.ForeignAmount, -x.CarryingAmountRon, -x.SettlementAmountRon,
        -x.DifferenceRon, x.GlAccountCode, 1, x.Id, @UserId
    FROM fin.FxDifference AS x
    JOIN fin.BankStatementLinePart AS p ON p.Id = x.BankStatementLinePartId AND p.BankStatementLineId = @LineId
    WHERE x.CompanyId = @CompanyId AND x.Source = 3 AND x.IsReversal = 0
      AND NOT EXISTS (SELECT 1 FROM fin.FxDifference AS r WHERE r.ReversalOfId = x.Id);

    SELECT x.Id, x.DifferenceDate, x.Source, x.AllocationId, x.PartnerId, x.Role, x.OpenItemId, x.CurrencyCode, x.ForeignAmount, x.DifferenceRon, x.IsIndexed,
        x.GlAccountCode, x.IsReversal,
        CASE x.Source
            WHEN 2 THEN (SELECT t.CounterGlAccountCode FROM fin.BankStatementLinePart AS p JOIN fin.TreasuryOperationType AS t ON t.Id = p.TreasuryOperationTypeId
                         WHERE p.Id = x.BankStatementLinePartId)
            WHEN 3 THEN (SELECT a.GlAccountCode FROM fin.BankStatementLinePart AS p JOIN fin.BankStatementLine AS l ON l.Id = p.BankStatementLineId
                         JOIN fin.TreasuryAccount AS a ON a.Id = l.TreasuryAccountId WHERE p.Id = x.BankStatementLinePartId)
        END AS CounterGlAccountCode
    FROM fin.FxDifference AS x JOIN @FxOut AS f ON f.Id = x.Id;
END;
