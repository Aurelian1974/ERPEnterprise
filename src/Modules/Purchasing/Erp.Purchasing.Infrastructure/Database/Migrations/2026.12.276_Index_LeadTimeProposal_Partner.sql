-- Achizitii A7 (02.04, A7 3.2; R96): ultima propunere de termen a furnizorului sau a articolului lui, citita la recalcularea zilnica
-- (purch.usp_LeadTimeProposal_Refresh); indecsii existenti acopera numai propunerile deschise (SQL-16).

CREATE INDEX IX_LeadTimeProposal_Partner ON purch.LeadTimeProposal (CompanyId, PartnerId, ItemVariantId, Id) INCLUDE ([Status], DeclaredDays, ProposedDays);
GO
