-- Pretul de lista al liniei (V2: pretul din lista de preturi inaintea discounturilor) nu e niciodata negativ: vine din motorul de preturi
-- (sales.PriceListLine.Price >= 0, CK_PriceListLine_Values) sau se copiaza de pe documentul-sursa, iar nota de credit are cantitatea negativa,
-- nu pretul. Constrangerea pazeste in baza regula pe care se sprijina rotunjirea marimii din sales.usp_Fact_Write, care ia semnul valorii de
-- lista numai din cantitate (NET-14, R112, pasul G98). WITH CHECK: liniile existente se verifica la adaugare.
ALTER TABLE sales.SalesQuoteLine WITH CHECK ADD CONSTRAINT CK_SalesQuoteLine_ListPrice CHECK (ListPrice IS NULL OR ListPrice >= 0);
ALTER TABLE sales.SalesOrderLine WITH CHECK ADD CONSTRAINT CK_SalesOrderLine_ListPrice CHECK (ListPrice IS NULL OR ListPrice >= 0);
ALTER TABLE sales.SalesDeliveryNoteLine WITH CHECK ADD CONSTRAINT CK_SalesDeliveryNoteLine_ListPrice CHECK (ListPrice IS NULL OR ListPrice >= 0);
ALTER TABLE sales.SalesInvoiceLine WITH CHECK ADD CONSTRAINT CK_SalesInvoiceLine_ListPrice CHECK (ListPrice IS NULL OR ListPrice >= 0);
GO
