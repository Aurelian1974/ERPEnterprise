CREATE OR ALTER PROCEDURE fin.usp_FiscalYear_StepDates
    @CompanyId  int,
    @Year       smallint
AS
BEGIN
    -- Datele pasilor inchiderii anului (C3 3.6; macheta c3-05; Fin 1.28), NULL pentru pasii nefacuti: impozitul pe profit contat (trimestrul 4),
    -- rezerva legala contata, ultima luna a anului inchisa, anul inchis, ultima repartizare a profitului validata, anul blocat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT
        (SELECT c.PostedAt FROM fin.ProfitTaxComputation AS c WHERE c.CompanyId = @CompanyId AND c.[Year] = @Year AND c.Quarter = 4 AND c.EntryId IS NOT NULL) AS ProfitTaxPostedAt,
        (SELECT ISNULL(e.ModifiedAt, e.ValidatedAt) FROM fin.FiscalYearCloseEntry AS k JOIN fin.JournalEntry AS e ON e.Id = k.EntryId
         WHERE k.FiscalYearId = y.Id AND k.Kind = 3 AND e.Status = 2) AS ReservePostedAt,
        (SELECT p.ClosedAt FROM fin.AccountingPeriod AS p WHERE p.FiscalYearId = y.Id AND p.EndDate = y.EndDate AND p.Status >= 3) AS LastMonthClosedAt,
        CASE WHEN y.Status >= 2 THEN y.ClosedAt END AS ClosedAt,
        (SELECT MAX(e.ValidatedAt) FROM fin.ProfitAppropriation AS a JOIN fin.JournalEntry AS e ON e.Id = a.EntryId
         WHERE a.FiscalYearId = y.Id AND e.Status = 2) AS AppropriatedAt,
        CASE WHEN y.Status = 3 THEN y.LockedAt END AS LockedAt
    FROM fin.FiscalYear AS y
    WHERE y.CompanyId = @CompanyId AND y.[Year] = @Year;
END;
