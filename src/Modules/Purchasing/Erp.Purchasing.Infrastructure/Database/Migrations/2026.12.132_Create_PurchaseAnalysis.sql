-- Achizitii A7.4 (02.04, A7 3.7, 3.8): valoarea atribuita si cea a furnizorului actual pe cererea de oferta (economiile din atribuiri, in tabloul de bord).
-- Vederile publicate pentru Raportare (vw_PurchaseFact, vw_SupplierPerformanceMonth, vw_SupplierEvaluation) sunt in Programmability/Views.

ALTER TABLE purch.Rfq ADD
    AwardedValueRon    decimal(19,4) NULL,
    IncumbentValueRon  decimal(19,4) NULL;
GO
