-- 02.15 M2.4b (Mijloace fixe): linia de imobilizare pe NIR (A4) si diferenta de pret NIR -> factura pe linia de imobilizare.
-- purch.GoodsReceiptLine.NonStockAssetKind: 0 linie obisnuita, 1 mijloc fix receptionat inaintea facturii (articol nestocabil; „231.PRL = 408”, coada „Imobilizari de preluat”, MFI-NIR).
-- purch.SupplierInvoiceLine.ReceiptNetAmountRon: valoarea neta in lei pusa de NIR pe 408 pentru cantitatea facturata a liniei de imobilizare din NIR; diferenta fata de
-- netul facturii merge pe 231.PRL si ajunge pe fisa prin DiferentaPretFactura (MFI-ADJ).
ALTER TABLE purch.GoodsReceiptLine ADD
    NonStockAssetKind tinyint NOT NULL CONSTRAINT DF_GoodsReceiptLine_NonStockAssetKind DEFAULT (0)
        CONSTRAINT CK_GoodsReceiptLine_NonStockAssetKind CHECK (NonStockAssetKind IN (0, 1));
GO

CREATE INDEX IX_GoodsReceiptLine_AssetKind ON purch.GoodsReceiptLine (NonStockAssetKind, ReceiptId) WHERE NonStockAssetKind > 0;
GO

ALTER TABLE purch.SupplierInvoiceLine ADD
    ReceiptNetAmountRon decimal(19,4) NOT NULL CONSTRAINT DF_SupplierInvoiceLine_ReceiptNet DEFAULT (0);
GO
