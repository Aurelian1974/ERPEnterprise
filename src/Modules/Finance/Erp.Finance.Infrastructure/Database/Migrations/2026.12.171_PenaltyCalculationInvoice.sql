-- Facturile de penalitati validate in Vanzari (F3 4.7 pasul 3, RAMAS 2.5): una pe partener si moneda a calculului, cu partida ei (tip 4). Calculul trece in
-- Facturat cand toate grupurile (partener, moneda) ale liniilor lui au factura.
CREATE TABLE fin.PenaltyCalculationInvoice (
    CalculationId  int           NOT NULL CONSTRAINT FK_PenaltyCalculationInvoice_Calculation REFERENCES fin.PenaltyCalculation (Id),
    PartnerId      int           NOT NULL CONSTRAINT FK_PenaltyCalculationInvoice_Partner REFERENCES core.Partner (Id),
    CurrencyCode   char(3)       NOT NULL,
    OpenItemId     bigint        NOT NULL CONSTRAINT FK_PenaltyCalculationInvoice_OpenItem REFERENCES fin.OpenItem (Id),
    CreatedAt      datetime2(3)  NOT NULL CONSTRAINT DF_PenaltyCalculationInvoice_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy      int           NOT NULL,
    CONSTRAINT PK_PenaltyCalculationInvoice PRIMARY KEY (CalculationId, PartnerId, CurrencyCode)
);
CREATE INDEX IX_PenaltyCalculationInvoice_OpenItemId ON fin.PenaltyCalculationInvoice (OpenItemId);
GO
