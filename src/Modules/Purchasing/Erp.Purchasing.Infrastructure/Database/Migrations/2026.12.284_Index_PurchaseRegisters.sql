-- Achizitii (02.04, A4 4.1, A5 11; R141): indecsii registrelor citite pe pagini de pe server (SQL-16).
-- Registrul facturilor de furnizor (purch.usp_SupplierInvoice_Register) fara filtru de stare: ordinea „cele mai noi intai” a firmei.
CREATE INDEX IX_SupplierInvoice_Date ON purch.SupplierInvoice (CompanyId, DocumentDate DESC, Id DESC);
-- Acelasi registru, numai facturile blocate la plata: putine fata de toate, deci index filtrat, in aceeasi ordine.
CREATE INDEX IX_SupplierInvoice_PaymentBlock ON purch.SupplierInvoice (CompanyId, DocumentDate DESC, Id DESC) INCLUDE ([Status], PartnerId)
    WHERE PaymentBlockReason IS NOT NULL;
-- „Receptii de azi” (purch.usp_GoodsReceipt_Warehouses, purch.usp_GoodsReceipt_Today): gestiunile cu NIR-uri ale firmei si NIR-urile unei gestiuni pe stare si zi,
-- cu moneda si valoarea adunate pentru cele validate azi.
CREATE INDEX IX_GoodsReceipt_Warehouse ON purch.GoodsReceipt (CompanyId, WarehouseId, [Status], ReceiptDate) INCLUDE (CurrencyCode, NetAmount);
GO
