-- Data alocarii numarului de inventar (plan 5.1, 13.12.2026, sesiunea 6 E7; Registrul numerelor de inventar, Cod 14-2-1 din OMFP 2634/2015): momentul
-- UTC in care fa.usp_Asset_AssignInventoryNumbers a dat numarul, la validarea documentului. Fisele numerotate inainte de migrare si cele preluate
-- initial (numarul scris in preluare) raman NULL: registrul arata pentru ele data intrarii, ca pana acum.
ALTER TABLE fa.Asset ADD InventoryNumberAllocatedAt datetime2(3) NULL;
GO
