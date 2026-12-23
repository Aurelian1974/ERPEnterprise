CREATE OR ALTER PROCEDURE purch.usp_SupplierPerformance_Months
    @CompanyId  int,
    @From       date,
    @To         date,
    @AllPartners bit,
    @PartnerIds core.IdList READONLY,
    @BuyerId    int = NULL
AS
BEGIN
    -- Instantaneele lunare pe perioada (02.04 A7 3.2), pentru scorul pe orice perioada (din sume, nu din medii). @BuyerId: doar furnizorii atribuiti achizitorului
    -- (BuyerDataScope = 1, A7 3.1). @AllPartners = 1: toti furnizorii (lista se ignora); @AllPartners = 0: numai furnizorii din @PartnerIds (core.IdList; lista
    -- goala = niciun furnizor). Cifrele (SP-29): procedura nu compara stari sau feluri cu cifre.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT m.PartnerId, p.Name AS PartnerName, m.[Month], m.Deliveries, m.OnTimeDeliveries, m.InFullDeliveries, m.OtifDeliveries, m.ReceivedQtyBase, m.IssueQtyBase,
           m.DiscrepancyReports, m.RejectedLots, m.Recalls, m.InvoicedNetRon, m.PriceDeviationRon, m.InvoicesWithOrder, m.InvoicesMatched, m.RfqSent, m.RfqAnswered,
           m.ConfirmDaysSum, m.Confirmations, m.LeadTimeDaysWeighted, m.LeadTimeValueRon, m.Score, m.Class, m.IsFrozen
    FROM purch.SupplierPerformanceMonth AS m
    JOIN core.Partner AS p ON p.Id = m.PartnerId
    WHERE m.CompanyId = @CompanyId AND m.[Month] BETWEEN DATEFROMPARTS(YEAR(@From), MONTH(@From), 1) AND @To
      AND (@AllPartners = 1 OR m.PartnerId IN (SELECT x.Id FROM @PartnerIds AS x))
      AND (@BuyerId IS NULL OR EXISTS (SELECT 1 FROM purch.BuyerAssignment AS b WHERE b.CompanyId = @CompanyId AND b.UserId = @BuyerId AND b.PartnerId = m.PartnerId))
    ORDER BY m.PartnerId, m.[Month];
END;
GO
