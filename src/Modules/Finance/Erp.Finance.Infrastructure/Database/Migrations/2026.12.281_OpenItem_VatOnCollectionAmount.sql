-- 02.02 (F3 3.7; Achizitii A5 4.7; R131): la factura de furnizor cu TVA la incasare si TVA partial nedeductibil pe 4428 ajunge numai partea deductibila,
-- iar partea nedeductibila e cheltuiala. VatOnCollectionAmountRon tine TVA-ul trecut pe 4428, cu semnul partidei (NULL = tot TVA-ul, ca la partidele
-- de dinaintea coloanei); VatOnCollectionRon e TVA-ul tratat la incasare (exigibil la plata, scazut de notele de credit, neexigibil in solduri), in
-- sensul documentului: partidele au semnul rolului (client +, furnizor -), deci coloana e pozitiva pe factura si negativa pe nota de credit sau pe
-- factura finala la care avansul regularizat depaseste TVA-ul liniilor; calculele nu folosesc ABS. Fara constrangere fata de VatAmountRon: pe factura
-- finala cu avans regularizat si TVA nedeductibil cele doua pot avea semne diferite.
ALTER TABLE fin.OpenItem ADD VatOnCollectionAmountRon decimal(19,2) NULL;
GO
ALTER TABLE fin.OpenItem ADD VatOnCollectionRon AS (ISNULL(VatOnCollectionAmountRon, VatAmountRon) * CASE WHEN Role = 1 THEN 1 ELSE -1 END);
GO
