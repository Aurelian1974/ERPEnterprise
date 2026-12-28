CREATE OR ALTER PROCEDURE fin.usp_FxDifference_Totals
    @CompanyId     int,
    @From          date,
    @To            date,
    @Source        tinyint = NULL,
    @CurrencyCode  char(3) = NULL,
    @PartnerId     int = NULL,
    @Search        nvarchar(100) = NULL
AS
BEGIN
    -- Totalurile diferentelor de curs pe cont (F4 10; macheta f4-02), pe toate randurile filtrului (fin.fn_FxDifferenceRows), nu numai pe cele aratate: numarul
    -- lor, castigurile si pierderile (ambele pozitive) si corectiile reevaluarii, cu semn. RECOMPILE: filtre optionale (SP-11).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT x.GlAccountCode, COUNT(*) AS Lines, SUM(CASE WHEN x.DifferenceRon > 0 THEN x.DifferenceRon ELSE 0 END) AS GainRon,
        SUM(CASE WHEN x.DifferenceRon < 0 THEN -x.DifferenceRon ELSE 0 END) AS LossRon,
        SUM(CASE WHEN x.IsCorrection = 1 THEN x.DifferenceRon ELSE 0 END) AS CorrectionsRon
    FROM fin.fn_FxDifferenceRows(@CompanyId, @From, @To, @Source, @CurrencyCode, @PartnerId, @Search) AS x
    GROUP BY x.GlAccountCode
    ORDER BY x.GlAccountCode
    OPTION (RECOMPILE);
END;
