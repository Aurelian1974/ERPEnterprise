CREATE OR ALTER PROCEDURE fin.usp_FxRevaluation_Lines
    @CompanyId       int,
    @RunId           int,
    @AfterDifference decimal(19,2) = NULL,
    @AfterId         bigint = NULL,
    @Take            int = 500
AS
BEGIN
    -- Liniile rularii de reevaluare (macheta f4-01), cele mai mari diferente intai. Pe pagini (SP-10): @Take linii de dupa ultima citita (@AfterDifference =
    -- diferenta ei fara semn, @AfterId; NULL = prima pagina, cea aratata pe ecran). ElementKind: 1 partida, 2 cont de trezorerie; Role: 1 client, 2 furnizor.
    -- SP-09, exceptie: pagina continua dupa expresia de sortare (diferenta fara semn); randurile se cauta dupa rulare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (@Take) l.Id, l.ElementKind, l.OpenItemId, COALESCE(o.DocumentNo, ta.Code) AS DocumentNo, l.PartnerId, p.Name AS PartnerName, l.Role, l.CurrencyCode,
        l.ForeignAmount, l.Rate, l.CarryingAmountRon, l.RevaluedAmountRon, l.DifferenceRon, l.GlAccountCode, l.CounterGlAccountCode, l.IsCorrection, l.CorrectedRunId
    FROM fin.FxRevaluationLine AS l
    JOIN fin.FxRevaluationRun AS r ON r.Id = l.RunId
    LEFT JOIN fin.OpenItem AS o ON o.Id = l.OpenItemId
    LEFT JOIN fin.TreasuryAccount AS ta ON ta.Id = l.TreasuryAccountId
    LEFT JOIN core.Partner AS p ON p.Id = l.PartnerId
    WHERE l.RunId = @RunId AND r.CompanyId = @CompanyId
      AND (@AfterId IS NULL OR ABS(l.DifferenceRon) < @AfterDifference OR (ABS(l.DifferenceRon) = @AfterDifference AND l.Id > @AfterId))
    ORDER BY ABS(l.DifferenceRon) DESC, l.Id;
END;
