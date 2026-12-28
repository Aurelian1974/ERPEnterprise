-- Achizitii (02.04, A3 4.5; R258): comanda se cauta dupa numar pe server, fara majuscule (SQL-24), ca facturile si NIR-urile (2026.12.277).
ALTER TABLE purch.PurchaseOrder ADD NumberKey AS UPPER(Number) PERSISTED;
GO
