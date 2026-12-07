-- Vanzari V2 (02.03, V2 3.7–3.9 si regula 2 din DocumentTypes): regulile de discount si exceptiile de pret si pe oferta, ca pe comanda (2026.12.153).
-- Oferta: exceptiile curente (Px*), cele aprobate (Approved*), nivelul de aprobare cerut de pret, blocarea si motivul exceptiei (tip 6). Linia: discountul
-- regulilor (costul si marja exista din 2026.12.139). Discounturile si exceptiile stau in sales.DocumentLineDiscount / sales.DocumentPriceException cu DocumentType = 1.
ALTER TABLE sales.SalesQuote ADD
    PriceApprovalLevel tinyint       NULL,
    PriceBlockKind     tinyint       NULL,
    PxManualPct        decimal(9,4)  NULL,
    PxTotalPct         decimal(9,4)  NULL,
    PxMinMarginPct     decimal(9,4)  NULL,
    PxBelowCost        bit           NOT NULL CONSTRAINT DF_SalesQuote_PxBelowCost DEFAULT (0),
    ApprovedManualPct  decimal(9,4)  NULL,
    ApprovedTotalPct   decimal(9,4)  NULL,
    ApprovedMarginPct  decimal(9,4)  NULL,
    ApprovedBelowCost  bit           NOT NULL CONSTRAINT DF_SalesQuote_ApprovedBelowCost DEFAULT (0),
    PriceReasonId      int           NULL CONSTRAINT FK_SalesQuote_PriceReason REFERENCES sales.ReasonCode (Id),
    PriceNote          nvarchar(500) NULL;
ALTER TABLE sales.SalesQuoteLine ADD
    RuleDiscountPct decimal(9,4)  NOT NULL CONSTRAINT DF_SalesQuoteLine_RuleDiscount DEFAULT (0);
GO
