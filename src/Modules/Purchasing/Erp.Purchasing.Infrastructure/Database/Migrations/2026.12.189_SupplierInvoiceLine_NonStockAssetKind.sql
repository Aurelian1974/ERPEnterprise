-- Linia de imobilizare a facturii de furnizor (02.15 M2 3.3, pasul M2.4; A5): NonStockAssetKind 1 imobilizare (coada „Imobilizări de preluat”, contare 231.PRL),
-- 2 investiție în curs (231.INV), 0 obișnuită. Doar pe liniile de serviciu/cheltuială (LineKind 2), care nu intră în stoc.
-- AssetRelease*: „Nu e imobilizare” (M2 3.3) – linia reîncadrată pe cheltuială, cu motivul, cine și când.
ALTER TABLE purch.SupplierInvoiceLine ADD
    NonStockAssetKind  tinyint       NOT NULL CONSTRAINT DF_SupplierInvoiceLine_NonStockAssetKind DEFAULT (0),
    AssetReleasedAt    datetime2(3)  NULL,
    AssetReleasedBy    int           NULL,
    AssetReleaseReason nvarchar(500) NULL;
GO

ALTER TABLE purch.SupplierInvoiceLine ADD CONSTRAINT CK_SupplierInvoiceLine_NonStockAssetKind
    CHECK (NonStockAssetKind IN (0, 1, 2) AND (NonStockAssetKind = 0 OR LineKind = 2));
GO

-- Liniile de imobilizare ale facturilor (coada M2): filtrate, mici.
CREATE INDEX IX_SupplierInvoiceLine_NonStockAssetKind ON purch.SupplierInvoiceLine (InvoiceId) INCLUDE (NonStockAssetKind) WHERE NonStockAssetKind > 0;
GO
