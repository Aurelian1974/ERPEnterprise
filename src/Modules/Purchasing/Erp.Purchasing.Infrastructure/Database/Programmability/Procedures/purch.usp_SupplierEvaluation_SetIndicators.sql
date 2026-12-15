CREATE OR ALTER PROCEDURE purch.usp_SupplierEvaluation_SetIndicators
    @CompanyId  int,
    @Id         bigint,
    @Indicators nvarchar(max)
AS
BEGIN
    -- Reimprospatarea indicatorilor (02.04 A7 3.3), doar in ciorna (53807).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE e SET Deliveries = i.Deliveries, OtdPct = i.OtdPct, InFullPct = i.InFullPct, OtifPct = i.OtifPct, QualityIssuePct = i.QualityIssuePct,
        PriceDeviationPct = i.PriceDeviationPct, InvoiceMatchPct = i.InvoiceMatchPct, RfqResponsePct = i.RfqResponsePct, ActualLeadTimeDays = i.ActualLeadTimeDays,
        SpendRon = i.SpendRon, CalculatedScore = i.CalculatedScore, CalculatedClass = i.CalculatedClass
    FROM purch.SupplierEvaluation AS e
    CROSS JOIN OPENJSON(@Indicators) WITH (Deliveries int, OtdPct decimal(9,2), InFullPct decimal(9,2), OtifPct decimal(9,2), QualityIssuePct decimal(9,4),
        PriceDeviationPct decimal(9,4), InvoiceMatchPct decimal(9,2), RfqResponsePct decimal(9,2), ActualLeadTimeDays decimal(9,2), SpendRon decimal(19,4),
        CalculatedScore decimal(9,2), CalculatedClass tinyint) AS i
    WHERE e.Id = @Id AND e.CompanyId = @CompanyId AND e.[Status] = 1;
    IF @@ROWCOUNT = 0
        THROW 53807, N'Evaluarea nu există sau nu mai e în ciornă.', 1;
END;
GO
