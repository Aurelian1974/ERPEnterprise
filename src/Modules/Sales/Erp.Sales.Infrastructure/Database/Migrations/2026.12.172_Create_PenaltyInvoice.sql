-- Facturile de penalitati create din calculele aprobate ale Finantelor (F3 4.7 pasul 3, PenalitatiCalculate; RAMAS Fin 2.5): o ciorna pe calcul, partener si
-- moneda (reluarea evenimentului nu dubleaza), legata de factura; la validare FacturaEmisa poarta calculul. Ciorna stearsa isi sterge legatura.
CREATE TABLE sales.PenaltyInvoice (
    InvoiceId              bigint        NOT NULL CONSTRAINT PK_PenaltyInvoice PRIMARY KEY
                                         CONSTRAINT FK_PenaltyInvoice_Invoice REFERENCES sales.SalesInvoice (Id),
    CompanyId              int           NOT NULL CONSTRAINT FK_PenaltyInvoice_Company REFERENCES core.Company (Id),
    PenaltyCalculationId   int           NOT NULL,
    PartnerId              int           NOT NULL CONSTRAINT FK_PenaltyInvoice_Partner REFERENCES core.Partner (Id),
    CurrencyCode           char(3)       NOT NULL,
    CreatedAt              datetime2(3)  NOT NULL CONSTRAINT DF_PenaltyInvoice_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy              int           NOT NULL
);
CREATE UNIQUE INDEX UX_PenaltyInvoice_Calculation ON sales.PenaltyInvoice (CompanyId, PenaltyCalculationId, PartnerId, CurrencyCode);
GO
