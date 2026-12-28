CREATE OR ALTER FUNCTION fin.fn_FxDifferenceRows(
    @CompanyId     int,
    @From          date,
    @To            date,
    @Source        tinyint,
    @CurrencyCode  char(3),
    @PartnerId     int,
    @Search        nvarchar(100)
)
RETURNS TABLE
AS
-- Diferentele de curs realizate ale firmei pe un interval, cu filtrele raportului (F4 10; macheta f4-02) si cu originea: partida si documentul pereche al
-- alocarii, sau conturile schimbului valutar. Sursa listei (fin.usp_FxDifference_List) si a totalurilor (fin.usp_FxDifference_Totals), ca sa nu difere.
-- Partenerul e cel efectiv, iar filtrul cuprinde si pe cei uniti in el (N5.6, SP-24). Source: 1 alocare, 2 schimb valutar, 3 iesire din cont, 4 indexare;
-- IsCorrection = corectia unei reevaluari (F4 4.6).
RETURN
    SELECT x.Id, x.DifferenceDate, x.Source, p.Id AS PartnerId, p.Name AS PartnerName, x.Role, x.OpenItemId, o.DocumentNo, x.AllocationId,
        other.DocumentNo AS CounterDocumentNo, ta.Code AS AccountCode, ca.Code AS CounterAccountCode, x.CurrencyCode, x.ForeignAmount, x.CarryingAmountRon,
        x.SettlementAmountRon, x.DifferenceRon, x.GlAccountCode, x.IsIndexed, x.IsReversal,
        CAST(CASE WHEN x.RevaluationRunId IS NOT NULL THEN 1 ELSE 0 END AS bit) AS IsCorrection
    FROM fin.FxDifference AS x
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = x.PartnerId
    LEFT JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, x.PartnerId)
    LEFT JOIN fin.OpenItem AS o ON o.Id = x.OpenItemId
    LEFT JOIN fin.Allocation AS a ON a.Id = x.AllocationId
    LEFT JOIN fin.OpenItem AS other ON other.Id = CASE WHEN a.DebitOpenItemId = x.OpenItemId THEN a.CreditOpenItemId ELSE a.DebitOpenItemId END
    LEFT JOIN fin.BankStatementLinePart AS bp ON bp.Id = x.BankStatementLinePartId
    LEFT JOIN fin.BankStatementLine AS bl ON bl.Id = bp.BankStatementLineId
    LEFT JOIN fin.TreasuryAccount AS ta ON ta.Id = bl.TreasuryAccountId
    LEFT JOIN fin.TreasuryAccount AS ca ON ca.Id = bp.CounterTreasuryAccountId
    WHERE x.CompanyId = @CompanyId AND x.DifferenceDate BETWEEN @From AND @To
      AND (@Source IS NULL OR x.Source = @Source) AND (@CurrencyCode IS NULL OR x.CurrencyCode = @CurrencyCode)
      AND (@PartnerId IS NULL OR x.PartnerId IN (SELECT m.PartnerId FROM core.fn_PartnerMembers(@PartnerId) AS m))
      AND (@Search IS NULL OR p.Name LIKE N'%' + @Search + N'%' OR o.DocumentNo LIKE N'%' + @Search + N'%' OR other.DocumentNo LIKE N'%' + @Search + N'%');
