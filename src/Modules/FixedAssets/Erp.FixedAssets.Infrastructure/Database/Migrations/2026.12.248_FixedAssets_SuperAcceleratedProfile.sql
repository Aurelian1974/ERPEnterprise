-- Metoda superaccelerata (plan 5.1, 13.12.2026; Codul fiscal art. 28 alin. (8^1)-(8^3), adaugate de OUG 8/2026, aplicabile din anul fiscal 2026):
-- primul an pana la 65 % pentru activele noi din subgrupele 2.1 si 2.4 puse in functiune in 2026. Profilul accelerat accepta acum pana la 65 %,
-- iar peste 50 % numai pe regimul fiscal (AllowedBooks = 2). Profilurile existente au cel mult 50 %, deci raman valide.
ALTER TABLE fa.DepreciationProfile DROP CONSTRAINT CK_DepreciationProfile_Accelerated;
GO

ALTER TABLE fa.DepreciationProfile ADD CONSTRAINT CK_DepreciationProfile_Accelerated
    CHECK (AcceleratedFirstYearPct > 0 AND AcceleratedFirstYearPct <= 65 AND (AcceleratedFirstYearPct <= 50 OR AllowedBooks = 2));
GO
