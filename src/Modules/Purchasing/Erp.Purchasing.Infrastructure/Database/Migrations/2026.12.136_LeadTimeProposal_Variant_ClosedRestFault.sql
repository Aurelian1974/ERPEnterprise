-- Achizitii A7 (02.04, A7 3.2 si 3.8): propunerea de termen pe varianta, din termenul declarat in catalogul furnizorului (SupplierItem.LeadTimeDays), si vina
-- restului inchis fara receptie pe linia de comanda (1 furnizorul: livrarea intra in indicatori ca nelivrata; 2 la cererea noastra: livrarea nu intra).
CREATE UNIQUE INDEX UX_LeadTimeProposal_OpenVariant ON purch.LeadTimeProposal (CompanyId, PartnerId, ItemVariantId) WHERE [Status] = 1 AND ItemVariantId IS NOT NULL;
GO

ALTER TABLE purch.PurchaseOrderLine ADD ClosedRestFault tinyint NULL
    CONSTRAINT CK_PurchaseOrderLine_ClosedRestFault CHECK (ClosedRestFault IN (1, 2));
GO
