-- Achizitii (02.04, A3 4.5, A7; R192): listele citite pe pagini, cele mai noi intai, au nevoie de ordinea lor in index (SQL-16, SP-10). Fara el, fiecare
-- pagina a unui export sorta din nou toate documentele firmei; facturile il au din 2026.12.284, DVI-urile din 2026.12.125.
-- Cererile de oferta se citesc dupa Id, dar raportul lor cere o perioada (SQL-18).
-- Liniile comenzii: registrul si contoarele (R258) aduna pe comanda cantitatea si daca linia e inchisa; fara ele in index, SQL Server isi construia la fiecare
-- citire un index temporar peste toate liniile (masurat pe 50.000 de comenzi: contoarele de la 1,2 s la 0,2 s).
CREATE INDEX IX_GoodsReceipt_Date ON purch.GoodsReceipt (CompanyId, ReceiptDate DESC, Id DESC);
CREATE INDEX IX_PurchaseOrder_Date ON purch.PurchaseOrder (CompanyId, DocDate DESC, Id DESC);
CREATE INDEX IX_Rfq_Date ON purch.Rfq (CompanyId, DocDate DESC, Id DESC);
CREATE INDEX IX_PurchaseOrderLine_Order ON purch.PurchaseOrderLine (OrderId) INCLUDE (QtyBase, IsClosed);
GO
