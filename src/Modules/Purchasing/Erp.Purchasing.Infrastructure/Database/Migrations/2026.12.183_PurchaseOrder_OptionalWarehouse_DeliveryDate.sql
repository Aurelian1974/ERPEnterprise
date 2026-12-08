-- Achizitii A3 (02.04, A3 3.1, schimbarea din 2026-12-08): gestiunea comenzii devine optionala (NIR-urile din aceeasi comanda pot intra in gestiuni diferite,
-- alese la receptie) si se adauga data de livrare = data comenzii + termenul de livrare al furnizorului (SupplierTerms.LeadTimeDays), fixata la salvare.
-- Comenzile existente primesc data de livrare din termenul actual al furnizorului (0 zile fara conditii).
ALTER TABLE purch.PurchaseOrder ALTER COLUMN DeliveryWarehouseId int NULL;
GO
ALTER TABLE purch.PurchaseOrder ADD DeliveryDate date NULL;
GO
UPDATE o SET DeliveryDate = DATEADD(DAY, ISNULL(t.LeadTimeDays, 0), o.DocDate)
FROM purch.PurchaseOrder AS o
LEFT JOIN purch.SupplierTerms AS t ON t.CompanyId = o.CompanyId AND t.PartnerId = o.PartnerId;
GO
ALTER TABLE purch.PurchaseOrder ALTER COLUMN DeliveryDate date NOT NULL;
GO
