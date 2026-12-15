CREATE OR ALTER PROCEDURE purch.usp_SupplierPerformance_Months
    @CompanyId  int,
    @From       date,
    @To         date,
    @PartnerIds nvarchar(max) = NULL,
    @BuyerId    int = NULL
AS
BEGIN
    -- Instantaneele lunare pe perioada (02.04 A7 3.2), pentru scorul pe orice perioada (din sume, nu din medii). @BuyerId: doar furnizorii atribuiti achizitorului
    -- (BuyerDataScope = 1, A7 3.1).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT m.PartnerId, p.Name AS PartnerName, m.[Month], m.Deliveries, m.OnTimeDeliveries, m.InFullDeliveries, m.OtifDeliveries, m.ReceivedQtyBase, m.IssueQtyBase,
           m.DiscrepancyReports, m.RejectedLots, m.Recalls, m.InvoicedNetRon, m.PriceDeviationRon, m.InvoicesWithOrder, m.InvoicesMatched, m.RfqSent, m.RfqAnswered,
           m.ConfirmDaysSum, m.Confirmations, m.LeadTimeDaysWeighted, m.LeadTimeValueRon, m.Score, m.Class, m.IsFrozen
    FROM purch.SupplierPerformanceMonth AS m
    JOIN core.Partner AS p ON p.Id = m.PartnerId
    WHERE m.CompanyId = @CompanyId AND m.[Month] BETWEEN DATEFROMPARTS(YEAR(@From), MONTH(@From), 1) AND @To
      AND (@PartnerIds IS NULL OR m.PartnerId IN (SELECT CAST([value] AS int) FROM OPENJSON(@PartnerIds)))
      AND (@BuyerId IS NULL OR EXISTS (SELECT 1 FROM purch.BuyerAssignment AS b WHERE b.CompanyId = @CompanyId AND b.UserId = @BuyerId AND b.PartnerId = m.PartnerId))
    ORDER BY m.PartnerId, m.[Month];
END;
GO
