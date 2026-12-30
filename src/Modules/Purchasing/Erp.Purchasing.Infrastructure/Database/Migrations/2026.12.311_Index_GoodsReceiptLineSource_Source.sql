-- NIR-urile facute dintr-o linie de factura (02.04, A5 4.11; R218), cautate dupa linia sursa: nota „se refactureaza” si stornarea interna a facturii nu trec cat timp unul
-- e in ciorna. Tabela e pe linia de NIR, deci nu are CompanyId; firma se verifica pe antetul NIR-ului.
CREATE INDEX IX_GoodsReceiptLineSource_Source ON purch.GoodsReceiptLineSource (SourceDocumentType, SourceLineId) INCLUDE (LineId);
GO
