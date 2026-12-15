CREATE OR ALTER PROCEDURE sales.usp_BillingPlan_Get
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Planul de facturare (02.03, V5 3.6): antetul, liniile, istoricul indexarilor si facturile emise pe perioade.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF NOT EXISTS (SELECT 1 FROM sales.BillingPlan WHERE Id = @Id AND CompanyId = @CompanyId)
        SET @Id = NULL;

    SELECT b.Id, b.Number, b.PartnerId, p.Name AS PartnerName, b.ContractRef, b.CurrencyCode, b.Frequency, b.IntervalCount, b.BillingDay, b.BillingMode,
           b.StartDate, b.EndDate, b.NextPeriodStart, b.NextBillingDate, b.LastBilledPeriodEnd, b.Indexation, b.IndexationPct, b.NextIndexationDate,
           b.AutoValidate, b.PaymentTermDays, b.PaymentMethodId, b.CostCenterId, b.ProjectId, b.Notes, b.SuspendReason, b.[Status], b.CreatedAt, b.RowVersion,
           b.IndexationCurrency, b.IndexationBaseRate
    FROM sales.BillingPlan AS b
    JOIN core.Partner AS p ON p.Id = b.PartnerId
    WHERE b.Id = @Id;

    SELECT l.Id, l.[LineNo], l.ItemVariantId, v.Code AS VariantCode, v.Name AS VariantName, l.LineText, l.UomId, u.Code AS UomCode, l.Qty, l.UnitPrice,
           l.VatRateId, l.ValidFrom, l.ValidTo, l.CostCenterId, l.ProjectId
    FROM sales.BillingPlanLine AS l
    JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
    LEFT JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    WHERE l.PlanId = @Id
    ORDER BY l.[LineNo];

    SELECT EffectiveFrom, Pct, Source, AmountBefore, AmountAfter, CreatedAt, Reference FROM sales.BillingPlanIndexation WHERE PlanId = @Id ORDER BY EffectiveFrom, Id;

    SELECT i.Id AS InvoiceId, i.Number, i.DocDate, i.BillingPeriodFrom AS PeriodFrom, i.BillingPeriodTo AS PeriodTo, i.TotalAmount, i.[Status]
    FROM sales.SalesInvoice AS i WHERE i.BillingPlanId = @Id ORDER BY i.BillingPeriodFrom DESC;
END;
