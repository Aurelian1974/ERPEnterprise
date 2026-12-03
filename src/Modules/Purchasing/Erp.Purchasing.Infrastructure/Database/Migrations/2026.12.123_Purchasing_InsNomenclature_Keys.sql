-- Achizitii A6.1 (02.04 A6 3.7, decizia 16): termenul de livrare, natura tranzactiei si modul de transport, pana acum text liber verificat de
-- aplicatie, devin chei straine spre nomenclatoarele INS din Nucleu (core.DeliveryTerm, core.TransactionNature, core.TransportMode).
ALTER TABLE purch.SupplierTerms ADD
    CONSTRAINT FK_SupplierTerms_DeliveryTerm FOREIGN KEY (Incoterm) REFERENCES core.DeliveryTerm (Code),
    CONSTRAINT FK_SupplierTerms_TransportMode FOREIGN KEY (TransportModeCode) REFERENCES core.TransportMode (Code),
    CONSTRAINT FK_SupplierTerms_TransactionNature FOREIGN KEY (TransactionNatureCode) REFERENCES core.TransactionNature (Code);
GO

ALTER TABLE purch.PurchaseOrder ADD
    CONSTRAINT FK_PurchaseOrder_DeliveryTerm FOREIGN KEY (Incoterm) REFERENCES core.DeliveryTerm (Code),
    CONSTRAINT FK_PurchaseOrder_TransportMode FOREIGN KEY (TransportModeCode) REFERENCES core.TransportMode (Code);
GO
