-- Achizitii A4.3 (02.04, A4 4.9): confirmarea prestarii serviciilor pe NIR. Cu 1, liniile de servicii ale comenzii se pot prelua pe un NIR (doar servicii, fara marfa),
-- fara miscare de stoc, contat ca cheltuiala pe 408 in luna prestarii; implicit 0 (serviciile le consuma factura, FF-CF).
ALTER TABLE purch.PurchaseSettings ADD ReceiveServicesOnReceipt bit NOT NULL CONSTRAINT DF_PurchaseSettings_ReceiveServicesOnReceipt DEFAULT (0);
GO
