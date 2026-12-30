CREATE OR ALTER VIEW purch.vw_PurchaseFact
AS
-- Vederea de analiza a achizitiilor (02.04 A7 3.7), publicata si pentru Raportare (02.13): un rand pe linie de document si tip de fapt (1 comandat, 2 receptionat,
-- 3 facturat, 4 returnat, 5 creditat), cu data, firma, furnizorul, achizitorul, varianta, gestiunea, centrul de cost, proiectul, moneda, tranzactia, cantitatea in UM
-- de baza si valoarea in lei fara TVA (la receptii si costul complet). Doar documentele validate (comenzile trimise, confirmate sau inchise); stornarea unui retur
-- nu e un fapt, iar returul stornat iese prin starea lui (R216).
-- Cifrele (SP-29): PurchaseOrder.[Status] 3 = confirmata, 4 = inchisa, 6 = trimisa; GoodsReceipt, SupplierInvoice si SupplierReturn.[Status] 3 = validat;
-- SupplierInvoice.DocKind 1 = factura, 2 = avans, 3 = nota de credit, CreditReason 3 = reducere de pret, IsInternalReversal 0 = nu e stornare interna;
-- GoodsReceipt.IsReversal 1 = NIR de stornare.
SELECT 1 AS FactType, o.CompanyId, o.DocDate AS FactDate, o.PartnerId, o.BuyerUserId, l.ItemVariantId, o.DeliveryWarehouseId AS WarehouseId, l.CostCenterId, l.ProjectId,
       o.CurrencyCode, o.TransactionTypeId, 'Purchasing.PurchaseOrder' AS DocType, o.Id AS DocId, l.Id AS LineId, l.QtyBase,
       CONVERT(decimal(19,4), CASE WHEN o.NetAmount = 0 THEN 0 ELSE l.NetAmount * o.NetAmountRon / o.NetAmount END) AS ValueRon, CAST(NULL AS decimal(19,4)) AS FullCostRon
FROM purch.PurchaseOrder AS o JOIN purch.PurchaseOrderLine AS l ON l.OrderId = o.Id
WHERE o.[Status] IN (3, 4, 6)
UNION ALL
SELECT 2, g.CompanyId, g.ReceiptDate, g.PartnerId, NULL, gl.ItemVariantId, g.WarehouseId, gl.CostCenterId, gl.ProjectId, g.CurrencyCode, g.TransactionTypeId,
       'Purchasing.GoodsReceipt', g.Id, gl.Id, gl.AcceptedQtyBase * CASE WHEN g.IsReversal = 1 THEN -1 ELSE 1 END, gl.NetAmountRon,
       CONVERT(decimal(19,4), gl.UnitCostRon * gl.AcceptedQtyBase)
FROM purch.GoodsReceipt AS g JOIN purch.GoodsReceiptLine AS gl ON gl.ReceiptId = g.Id
WHERE g.[Status] = 3
UNION ALL
-- Facturile (DocKind 1) si avansurile (2) sunt facturat (3), cu semnul liniei (regularizarea avansului pe factura finala e negativa); notele de credit (3), stocate cu
-- sume negative, sunt creditat (5), cu valoarea si cantitatea pozitive. Linia unei reduceri de pret (CreditReason 3, legata de linia facturii; A5 4.11, R212) nu are
-- cantitate: are numai valoare.
SELECT CASE WHEN i.DocKind = 3 THEN 5 ELSE 3 END, i.CompanyId, i.DocumentDate, i.PartnerId, NULL, il.ItemVariantId, i.WarehouseId, ISNULL(il.CostCenterId, i.CostCenterId),
       ISNULL(il.ProjectId, i.ProjectId), i.CurrencyCode, i.TransactionTypeId, CASE WHEN i.DocKind = 3 THEN 'Purchasing.SupplierCreditNote' ELSE 'Purchasing.SupplierInvoice' END,
       i.Id, il.Id, CASE WHEN i.CreditReason = 3 AND il.SourceLineId IS NOT NULL THEN 0 WHEN i.DocKind = 3 THEN -il.QtyBase ELSE il.QtyBase END,
       CASE WHEN i.DocKind = 3 THEN -il.NetAmountRon ELSE il.NetAmountRon END, NULL
FROM purch.SupplierInvoice AS i JOIN purch.SupplierInvoiceLine AS il ON il.InvoiceId = i.Id
WHERE i.[Status] = 3 AND i.IsInternalReversal = 0 AND i.DocKind IN (1, 2, 3)
UNION ALL
SELECT 4, r.CompanyId, r.ReturnDate, r.PartnerId, NULL, rl.ItemVariantId, r.WarehouseId, rl.CostCenterId, rl.ProjectId, r.CurrencyCode, r.TransactionTypeId,
       'Purchasing.SupplierReturn', r.Id, rl.Id, rl.QtyBase, rl.NetAmountRon, rl.CostAmountRon
FROM purch.SupplierReturn AS r JOIN purch.SupplierReturnLine AS rl ON rl.ReturnId = r.Id
WHERE r.[Status] = 3 AND r.ReversalOfId IS NULL;
GO
