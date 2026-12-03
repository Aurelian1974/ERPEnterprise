CREATE OR ALTER VIEW purch.vw_SupplierEvaluation
AS
-- Vederea publicata pentru Raportare (02.04 A7 3.7): evaluarile validate ale furnizorilor.
SELECT CompanyId, Id AS EvaluationId, Number, PartnerId, PeriodFrom, PeriodTo, CalculatedScore, ManualScore, FinalScore, FinalClass, Decision, NextEvaluationDate, ApprovedAt
FROM purch.SupplierEvaluation
WHERE [Status] = 3;
GO
