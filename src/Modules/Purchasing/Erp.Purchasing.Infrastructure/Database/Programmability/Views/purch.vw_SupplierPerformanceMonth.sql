CREATE OR ALTER VIEW purch.vw_SupplierPerformanceMonth
AS
-- Vederea publicata pentru Raportare (02.04 A7 3.7): instantaneele lunare ale performantei furnizorilor, cu numaratorii si numitorii.
SELECT CompanyId, PartnerId, [Month], Deliveries, OnTimeDeliveries, InFullDeliveries, OtifDeliveries, ReceivedQtyBase, IssueQtyBase, DiscrepancyReports, RejectedLots, Recalls,
       InvoicedNetRon, PriceDeviationRon, InvoicesWithOrder, InvoicesMatched, RfqSent, RfqAnswered, ConfirmDaysSum, Confirmations, LeadTimeDaysWeighted, LeadTimeValueRon,
       Score, Class, IsFrozen
FROM purch.SupplierPerformanceMonth;
GO
