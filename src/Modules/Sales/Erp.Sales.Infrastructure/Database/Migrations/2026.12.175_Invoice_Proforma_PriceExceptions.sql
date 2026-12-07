-- Vanzari V2 (02.03, V2 3.9): exceptiile de pret si pe factura fara sursa (FV-MAN) si pe proforma scrisa de mana (PF-MAN), ca pe oferta si comanda
-- (2026.12.153, 2026.12.174). Antetul: exceptiile curente (Px*), cele aprobate (Approved*), nivelul cerut, blocarea, motivul (tip 6) si nota. Linia: discountul
-- regulilor si marja (costul liniei de factura exista din 2026.12.146). Discounturile si exceptiile stau in sales.DocumentLineDiscount /
-- sales.DocumentPriceException cu DocumentType = 3 (proforma) sau 6 (factura). Jurnalul aprobarilor primeste si cele doua tipuri.
ALTER TABLE sales.SalesInvoice ADD
    PriceApprovalLevel tinyint       NULL,
    PriceBlockKind     tinyint       NULL,
    PxManualPct        decimal(9,4)  NULL,
    PxTotalPct         decimal(9,4)  NULL,
    PxMinMarginPct     decimal(9,4)  NULL,
    PxBelowCost        bit           NOT NULL CONSTRAINT DF_SalesInvoice_PxBelowCost DEFAULT (0),
    ApprovedManualPct  decimal(9,4)  NULL,
    ApprovedTotalPct   decimal(9,4)  NULL,
    ApprovedMarginPct  decimal(9,4)  NULL,
    ApprovedBelowCost  bit           NOT NULL CONSTRAINT DF_SalesInvoice_ApprovedBelowCost DEFAULT (0),
    PriceReasonId      int           NULL CONSTRAINT FK_SalesInvoice_PriceReason REFERENCES sales.ReasonCode (Id),
    PriceNote          nvarchar(500) NULL;
ALTER TABLE sales.SalesInvoiceLine ADD
    RuleDiscountPct decimal(9,4) NOT NULL CONSTRAINT DF_SalesInvoiceLine_RuleDiscount DEFAULT (0),
    MarginPct       decimal(9,4) NULL;
ALTER TABLE sales.SalesProforma ADD
    PriceApprovalLevel tinyint       NULL,
    PriceBlockKind     tinyint       NULL,
    PxManualPct        decimal(9,4)  NULL,
    PxTotalPct         decimal(9,4)  NULL,
    PxMinMarginPct     decimal(9,4)  NULL,
    PxBelowCost        bit           NOT NULL CONSTRAINT DF_SalesProforma_PxBelowCost DEFAULT (0),
    ApprovedManualPct  decimal(9,4)  NULL,
    ApprovedTotalPct   decimal(9,4)  NULL,
    ApprovedMarginPct  decimal(9,4)  NULL,
    ApprovedBelowCost  bit           NOT NULL CONSTRAINT DF_SalesProforma_ApprovedBelowCost DEFAULT (0),
    PriceReasonId      int           NULL CONSTRAINT FK_SalesProforma_PriceReason REFERENCES sales.ReasonCode (Id),
    PriceNote          nvarchar(500) NULL;
ALTER TABLE sales.SalesProformaLine ADD
    RuleDiscountPct decimal(9,4)  NOT NULL CONSTRAINT DF_SalesProformaLine_RuleDiscount DEFAULT (0),
    UnitCostRon     decimal(19,6) NULL,
    MarginPct       decimal(9,4)  NULL;
GO

ALTER TABLE sales.SalesApproval DROP CONSTRAINT CK_SalesApproval;
GO
ALTER TABLE sales.SalesApproval ADD CONSTRAINT CK_SalesApproval CHECK (DocumentType IN (1, 2, 3, 6, 7) AND [Action] IN (1, 2, 3));
GO
