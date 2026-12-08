-- Achizitii A5/A6 (02.04, A5 regula 3, A6 4.3; decizia din 08.12.2026): felul liniei de factura propus din articol pentru serviciile nestocabile:
-- 3 cost de achizitie (transport, vama; intra in costul marfii), 6 taxe vamale refacturate de comisionar (fara TVA, „446 = 401”). Fara rand = serviciu obisnuit.
-- Marcajul e al articolului (comun grupului, ca nomenclatorul), detinut de Achizitii; pe factura in ciorna felul se poate schimba (usp_SupplierInvoiceLine_SetKind).
CREATE TABLE purch.ItemPurchaseSettings (
    Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ItemPurchaseSettings PRIMARY KEY,
    ItemId          int               NOT NULL CONSTRAINT FK_ItemPurchaseSettings_Item REFERENCES core.Item (Id),
    InvoiceLineKind tinyint           NOT NULL CONSTRAINT CK_ItemPurchaseSettings_InvoiceLineKind CHECK (InvoiceLineKind IN (3, 6)),
    CreatedAt       datetime2(3)      NOT NULL CONSTRAINT DF_ItemPurchaseSettings_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy       int               NOT NULL,
    ModifiedAt      datetime2(3)      NULL,
    ModifiedBy      int               NULL,
    RowVersion      rowversion        NOT NULL
);
CREATE UNIQUE INDEX UX_ItemPurchaseSettings_ItemId ON purch.ItemPurchaseSettings (ItemId);
GO
