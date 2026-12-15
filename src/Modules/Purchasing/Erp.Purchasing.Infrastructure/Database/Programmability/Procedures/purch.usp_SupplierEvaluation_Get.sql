CREATE OR ALTER PROCEDURE purch.usp_SupplierEvaluation_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Evaluarea furnizorului (02.04 A7 3.3): antetul cu indicatorii si scorurile (si blocarea curenta a furnizorului in firma), criteriile notate, planul de actiuni.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT e.Id, e.Number, e.CampaignId, e.PartnerId, p.Name AS PartnerName, e.BuyerUserId, e.PeriodFrom, e.PeriodTo, e.Deliveries, e.OtdPct, e.InFullPct, e.OtifPct,
           e.QualityIssuePct, e.PriceDeviationPct, e.InvoiceMatchPct, e.RfqResponsePct, e.ActualLeadTimeDays, e.SpendRon, e.CalculatedScore, e.CalculatedClass,
           e.ManualScore, e.FinalScore, e.FinalClass, e.ProposedDecision, e.Decision, e.DecisionReason, e.NextEvaluationDate, e.[Status], e.SubmittedAt, e.ApprovedBy,
           e.ApprovedAt, e.ReturnComment, e.RowVersion,
           CAST(ISNULL(t.IsBlocked, 0) AS bit) AS SupplierBlocked, t.BlockReason AS SupplierBlockReason
    FROM purch.SupplierEvaluation AS e JOIN core.Partner AS p ON p.Id = e.PartnerId
    LEFT JOIN purch.SupplierTerms AS t ON t.CompanyId = e.CompanyId AND t.PartnerId = e.PartnerId
    WHERE e.Id = @Id AND e.CompanyId = @CompanyId;

    SELECT c.Id, c.CriterionId, d.Code, d.Name, d.IsRequired, d.HasExpiry, c.Rating, c.Notes, c.ExpiresOn
    FROM purch.SupplierEvaluationCriterion AS c JOIN purch.EvaluationCriterionDef AS d ON d.Id = c.CriterionId
    JOIN purch.SupplierEvaluation AS e ON e.Id = c.EvaluationId AND e.CompanyId = @CompanyId
    WHERE c.EvaluationId = @Id
    ORDER BY d.SortOrder, d.Id;

    SELECT a.Id, a.Description, a.ResponsibleSide, a.Responsible, a.DueDate, a.[Status]
    FROM purch.SupplierEvaluationAction AS a JOIN purch.SupplierEvaluation AS e ON e.Id = a.EvaluationId AND e.CompanyId = @CompanyId
    WHERE a.EvaluationId = @Id
    ORDER BY a.DueDate, a.Id;
END;
GO
