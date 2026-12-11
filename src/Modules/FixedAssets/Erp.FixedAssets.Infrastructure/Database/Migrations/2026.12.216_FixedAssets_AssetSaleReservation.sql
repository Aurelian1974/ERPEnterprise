-- 02.15 M5 Iesirile, pasul M5.3: rezervarea fisei pe factura FV-MF in ciorna (M5 3.2 pasul 1, 4.5; 65603). O fisa e pe cel mult o factura;
-- rezervarea se scrie la salvarea ciornei, se elibereaza la stergerea ei si se inlocuieste de iesirea IMF-VZ la validarea facturii. Factura si linia
-- sunt ale Vanzarilor (fara cheie straina intre module).
CREATE TABLE fa.AssetSaleReservation (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetSaleReservation PRIMARY KEY,
    CompanyId             int               NOT NULL CONSTRAINT FK_AssetSaleReservation_Company REFERENCES core.Company(Id),
    AssetId               bigint            NOT NULL CONSTRAINT FK_AssetSaleReservation_Asset REFERENCES fa.Asset(Id),
    SalesInvoiceId        bigint            NOT NULL,
    CreatedAt             datetime2(3)      NOT NULL CONSTRAINT DF_AssetSaleReservation_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy             int               NOT NULL
);
CREATE UNIQUE INDEX UX_AssetSaleReservation_Asset ON fa.AssetSaleReservation (AssetId);
CREATE INDEX IX_AssetSaleReservation_Invoice ON fa.AssetSaleReservation (CompanyId, SalesInvoiceId);
GO

