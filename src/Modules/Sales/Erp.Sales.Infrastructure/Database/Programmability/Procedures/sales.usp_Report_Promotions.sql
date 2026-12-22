CREATE OR ALTER PROCEDURE sales.usp_Report_Promotions
    @CompanyId int,
    @From      date,
    @To        date,
    @AgentId   int = NULL,
    @Team      bit = 0
AS
BEGIN
    -- Promotiile si discounturile pe regula (02.03, V7 10; V2): discountul acordat pe comenzile confirmate si pe facturile fara sursa validate dintre @From
    -- si @To (in lei, la cursul documentului) si vanzarea neta si costul generate, din faptul de vanzare al facturilor din perioada ale caror linii vin din
    -- liniile cu regula (direct sau prin aviz; regula de nivel document acopera toate liniile documentului). @AgentId restrange la documentele agentului,
    -- cu @Team si la ale echipei lui.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);

    CREATE TABLE #G (DiscountRuleId int NOT NULL, DocumentType tinyint NOT NULL, DocumentId bigint NOT NULL, LineId bigint NULL, AmountRon decimal(19,2) NOT NULL);

    INSERT INTO #G (DiscountRuleId, DocumentType, DocumentId, LineId, AmountRon)
    SELECT d.DiscountRuleId, 2, o.Id, d.LineId, (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(d.Amount AS decimal(19,2)) * CAST(o.ExchangeRate AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd)
    FROM sales.DocumentLineDiscount AS d
    JOIN sales.SalesOrder AS o ON o.Id = d.DocumentId
    WHERE d.CompanyId = @CompanyId AND d.DocumentType = 2 AND d.DiscountRuleId IS NOT NULL AND d.BonusVariantId IS NULL AND o.[Status] IN (3, 4)
      AND o.DocDate BETWEEN @From AND @To AND (@AgentId IS NULL OR o.SalesAgentId = @AgentId OR (@Team = 1 AND o.SalesAgentId IN (SELECT ta.Id FROM sales.SalesAgent AS ta WHERE ta.ManagerAgentId = @AgentId)))
    UNION ALL
    SELECT d.DiscountRuleId, 6, i.Id, d.LineId, (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundAmount(CAST(d.Amount AS decimal(19,2)) * CAST(i.ExchangeRate AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd)
    FROM sales.DocumentLineDiscount AS d
    JOIN sales.SalesInvoice AS i ON i.Id = d.DocumentId
    WHERE d.CompanyId = @CompanyId AND d.DocumentType = 6 AND d.DiscountRuleId IS NOT NULL AND d.BonusVariantId IS NULL AND i.[Status] IN (3, 4, 8)
      AND i.DocDate BETWEEN @From AND @To AND (@AgentId IS NULL OR i.SalesAgentId = @AgentId OR (@Team = 1 AND i.SalesAgentId IN (SELECT ta.Id FROM sales.SalesAgent AS ta WHERE ta.ManagerAgentId = @AgentId)));

    WITH s AS (
        SELECT DISTINCT g.DiscountRuleId, f.Id AS FactLineId, f.NetAmountRon, f.CostAmountRon
        FROM sales.SalesFactLine AS f
        JOIN sales.SalesInvoiceLine AS il ON il.Id = f.InvoiceLineId
        LEFT JOIN sales.SalesDeliveryNoteLine AS dl ON dl.Id = il.DeliveryNoteLineId
        LEFT JOIN sales.SalesOrderLine AS ol ON ol.Id = ISNULL(il.SalesOrderLineId, dl.SalesOrderLineId)
        JOIN #G AS g ON (g.DocumentType = 2 AND ol.Id IS NOT NULL AND g.DocumentId = ol.SalesOrderId AND (g.LineId IS NULL OR g.LineId = ol.Id))
                     OR (g.DocumentType = 6 AND g.DocumentId = il.InvoiceId AND (g.LineId IS NULL OR g.LineId = il.Id))
        WHERE f.CompanyId = @CompanyId AND f.DocDate BETWEEN @From AND @To AND f.AdjustmentOfLineId IS NULL AND f.IsReversal = 0
    ),
    a AS (
        SELECT DiscountRuleId, COUNT(DISTINCT CAST(DocumentType AS varchar(3)) + ':' + CAST(DocumentId AS varchar(20))) AS Documents, SUM(AmountRon) AS DiscountAmountRon
        FROM #G GROUP BY DiscountRuleId
    ),
    t AS (SELECT DiscountRuleId, SUM(NetAmountRon) AS NetAmountRon, SUM(CostAmountRon) AS CostAmountRon FROM s GROUP BY DiscountRuleId)
    SELECT r.Id AS DiscountRuleId, r.Code, r.Name, r.IsPromotion, a.Documents, a.DiscountAmountRon, ISNULL(t.NetAmountRon, 0) AS NetAmountRon,
           ISNULL(t.CostAmountRon, 0) AS CostAmountRon
    FROM a
    JOIN sales.DiscountRule AS r ON r.Id = a.DiscountRuleId
    LEFT JOIN t ON t.DiscountRuleId = a.DiscountRuleId
    ORDER BY a.DiscountAmountRon DESC, r.Id;
END;
