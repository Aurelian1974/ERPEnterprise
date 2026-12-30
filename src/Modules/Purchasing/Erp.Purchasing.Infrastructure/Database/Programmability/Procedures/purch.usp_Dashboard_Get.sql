CREATE OR ALTER PROCEDURE purch.usp_Dashboard_Get
    @CompanyId int,
    @Today     date,
    @BuyerId   int = NULL
AS
BEGIN
    -- Tabloul de bord al achizitiilor (02.04 A7 3.8): indicatorii (primul set) si alertele (al doilea set). @BuyerId: doar furnizorii atribuiti achizitorului.
    -- Receptiile nefacturate se socotesc ca in purch.usp_ReceivedNotInvoiced (R218): cu purch.fn_ReceiptLineInvoicedQty si fara liniile stornate.
    -- Cifrele (SP-29): PurchaseOrder.[Status] 3 = confirmata, 4 = inchisa, 5 = aprobata, 6 = trimisa; SupplierInvoice.[Status] 3 si GoodsReceipt.[Status] 3 = validat;
    -- ImportShipment.[Status] sub 6 = dosar deschis (6 = costuri complete); SupplierPriceList.[Status] 2 = activa; SupplierEvaluation.[Status] 1 = ciorna, 2 = trimisa la
    -- aprobare, 3 = validata; SupplierEvaluationAction.[Status] 3 = inchisa; LeadTimeProposal.[Status] 1 = deschisa; SupplierPerformanceMonth.Class 3 = C, 9 = date
    -- insuficiente. Kind, la al doilea set.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Month date = DATEFROMPARTS(YEAR(@Today), MONTH(@Today), 1);
    DECLARE @P TABLE (PartnerId int PRIMARY KEY);
    IF @BuyerId IS NOT NULL
        INSERT INTO @P SELECT DISTINCT PartnerId FROM purch.BuyerAssignment WHERE CompanyId = @CompanyId AND UserId = @BuyerId AND PartnerId IS NOT NULL;

    SELECT
        CONVERT(decimal(19,4), ISNULL((SELECT SUM(o.NetAmountRon) FROM purch.PurchaseOrder AS o WHERE o.CompanyId = @CompanyId AND o.[Status] IN (3, 4, 6)
            AND o.DocDate >= @Month AND (@BuyerId IS NULL OR o.PartnerId IN (SELECT PartnerId FROM @P))), 0)) AS OrderedThisMonthRon,
        (SELECT CONVERT(decimal(9,2), SUM(m.OtifDeliveries) * 100.0 / NULLIF(SUM(m.Deliveries), 0)) FROM purch.SupplierPerformanceMonth AS m
            WHERE m.CompanyId = @CompanyId AND m.[Month] >= DATEADD(month, -2, @Month) AND (@BuyerId IS NULL OR m.PartnerId IN (SELECT PartnerId FROM @P))) AS Otif3MonthsPct,
        (SELECT COUNT(*) FROM purch.PurchaseOrderSchedule AS s JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId JOIN purch.PurchaseOrder AS o ON o.Id = l.OrderId
            WHERE o.CompanyId = @CompanyId AND o.[Status] IN (3, 6) AND s.IsOpen = 1 AND s.ExpectedDate < @Today
              AND (@BuyerId IS NULL OR o.PartnerId IN (SELECT PartnerId FROM @P))) AS LateDeliveries,
        (SELECT COUNT(*) FROM purch.SupplierInvoice AS i WHERE i.CompanyId = @CompanyId AND i.[Status] = 3 AND i.PaymentBlockReason IS NOT NULL
            AND (@BuyerId IS NULL OR i.PartnerId IN (SELECT PartnerId FROM @P))) AS BlockedInvoices,
        CONVERT(decimal(19,4), ISNULL((SELECT SUM(gl.NetAmountRon * CAST(gl.AcceptedQtyBase - k.Qty AS decimal(19,6)) / gl.AcceptedQtyBase)
            FROM purch.GoodsReceipt AS g JOIN purch.GoodsReceiptLine AS gl ON gl.ReceiptId = g.Id
            CROSS APPLY purch.fn_ReceiptLineInvoicedQty(@CompanyId, gl.Id) AS k
            WHERE g.CompanyId = @CompanyId AND g.[Status] = 3 AND g.IsReversal = 0 AND gl.AcceptedQtyBase > k.Qty
              AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS rv WHERE rv.ReversalOfLineId = gl.Id)
              AND (@BuyerId IS NULL OR g.PartnerId IN (SELECT PartnerId FROM @P))), 0)) AS UnbilledReceiptsRon,
        (SELECT COUNT(*) FROM purch.ImportShipment AS s WHERE s.CompanyId = @CompanyId AND s.[Status] < 6) AS OpenImports,
        CONVERT(decimal(19,4), ISNULL((SELECT SUM(r.IncumbentValueRon - r.AwardedValueRon) FROM purch.Rfq AS r WHERE r.CompanyId = @CompanyId AND r.IncumbentValueRon IS NOT NULL
            AND r.AwardedAt >= DATEFROMPARTS(YEAR(@Today), 1, 1)), 0)) AS AwardSavingsYtdRon;

    -- Alertele: Kind 1 comanda neconfirmata de peste 3 zile, 2 livrare intarziata, 3 lista de preturi care expira, 4 certificat care expira, 5 evaluare scadenta,
    -- 6 actiune cu termen depasit, 7 propunere de termen, 8 furnizor din clasa C cu comenzi deschise, 9 furnizor blocat (FurnizorBlocat, A1/A7; primele in lista).
    SELECT TOP (200) a.Kind, a.PartnerId, p.Name AS PartnerName, a.DocType, a.DocId, a.Number, a.[Date], a.Detail
    FROM (
        SELECT 1 AS Kind, o.PartnerId, 'Purchasing.PurchaseOrder' AS DocType, o.Id AS DocId, o.Number, CAST(o.SentAt AS date) AS [Date], CAST(NULL AS nvarchar(300)) AS Detail
        FROM purch.PurchaseOrder AS o
        WHERE o.CompanyId = @CompanyId AND o.[Status] = 6 AND o.ConfirmationRequired = 1 AND o.ConfirmedAt IS NULL AND o.SentAt < DATEADD(day, -3, CAST(@Today AS datetime2(3)))
        UNION ALL
        SELECT 2, o.PartnerId, 'Purchasing.PurchaseOrder', o.Id, o.Number, MIN(s.ExpectedDate), NULL
        FROM purch.PurchaseOrderSchedule AS s JOIN purch.PurchaseOrderLine AS l ON l.Id = s.LineId JOIN purch.PurchaseOrder AS o ON o.Id = l.OrderId
        WHERE o.CompanyId = @CompanyId AND o.[Status] IN (3, 6) AND s.IsOpen = 1 AND s.ExpectedDate < @Today
        GROUP BY o.PartnerId, o.Id, o.Number
        UNION ALL
        SELECT 3, l.PartnerId, 'Purchasing.SupplierPriceList', l.Id, l.Code, l.ValidTo, l.Name
        FROM purch.SupplierPriceList AS l WHERE l.CompanyId = @CompanyId AND l.[Status] = 2 AND l.ValidTo BETWEEN @Today AND DATEADD(day, 30, @Today)
        UNION ALL
        SELECT 4, e.PartnerId, 'Purchasing.SupplierEvaluation', e.Id, e.Number, c.ExpiresOn, d.Name
        FROM purch.SupplierEvaluationCriterion AS c JOIN purch.SupplierEvaluation AS e ON e.Id = c.EvaluationId JOIN purch.EvaluationCriterionDef AS d ON d.Id = c.CriterionId
        WHERE e.CompanyId = @CompanyId AND e.[Status] = 3 AND c.ExpiresOn BETWEEN @Today AND DATEADD(day, 30, @Today)
        UNION ALL
        SELECT 5, e.PartnerId, 'Purchasing.SupplierEvaluation', e.Id, e.Number, e.NextEvaluationDate, NULL
        FROM purch.SupplierEvaluation AS e WHERE e.CompanyId = @CompanyId AND e.[Status] = 3 AND e.NextEvaluationDate <= DATEADD(day, 30, @Today)
          AND NOT EXISTS (SELECT 1 FROM purch.SupplierEvaluation AS n WHERE n.CompanyId = e.CompanyId AND n.PartnerId = e.PartnerId AND n.PeriodTo > e.PeriodTo AND n.[Status] IN (1, 2, 3))
        UNION ALL
        SELECT 6, e.PartnerId, 'Purchasing.SupplierEvaluation', e.Id, e.Number, a.DueDate, a.Description
        FROM purch.SupplierEvaluationAction AS a JOIN purch.SupplierEvaluation AS e ON e.Id = a.EvaluationId
        WHERE e.CompanyId = @CompanyId AND a.[Status] <> 3 AND a.DueDate < @Today
        UNION ALL
        SELECT 7, x.PartnerId, 'Purchasing.LeadTimeProposal', x.Id, NULL, CAST(x.CreatedAt AS date),
               CONCAT(x.DeclaredDays, N' → ', x.ProposedDays, N' zile')
        FROM purch.LeadTimeProposal AS x WHERE x.CompanyId = @CompanyId AND x.[Status] = 1
        UNION ALL
        SELECT 8, m.PartnerId, NULL, NULL, NULL, m.[Month], NULL
        FROM purch.SupplierPerformanceMonth AS m
        WHERE m.CompanyId = @CompanyId AND m.[Month] = (SELECT MAX(z.[Month]) FROM purch.SupplierPerformanceMonth AS z WHERE z.CompanyId = @CompanyId AND z.PartnerId = m.PartnerId
                                                        AND z.Class <> 9)
          AND m.Class = 3 AND EXISTS (SELECT 1 FROM purch.PurchaseOrder AS o WHERE o.CompanyId = @CompanyId AND o.PartnerId = m.PartnerId AND o.[Status] IN (3, 5, 6))
        UNION ALL
        SELECT 9, t.PartnerId, NULL, NULL, NULL, CAST(ISNULL(t.ModifiedAt, t.CreatedAt) AS date), t.BlockReason
        FROM purch.SupplierTerms AS t WHERE t.CompanyId = @CompanyId AND t.IsBlocked = 1
    ) AS a
    JOIN core.Partner AS p ON p.Id = a.PartnerId
    WHERE @BuyerId IS NULL OR a.PartnerId IN (SELECT PartnerId FROM @P)
    ORDER BY CASE WHEN a.Kind = 9 THEN 0 ELSE a.Kind END, a.[Date];
END;
GO
