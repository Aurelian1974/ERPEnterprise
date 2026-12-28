-- Suma incasata a facturii de vanzare, in moneda ei (R261; 02.03, V5 3.1): din ea vin starea Incasata si facturile restante (V7 3.6). Pana acum nicio
-- incasare nu schimba starea facturii.
-- NULL = factura validata inainte de aceasta versiune, inca neverificata: jobul zilnic al analizelor (SalesAnalysisJob) ii ia suma din Finante si ii pune
-- starea. Partea incasata tinuta pe randurile de vanzare (V7 3.2) nu ajunge pentru asta: e in lei, la cursul incasarii.
-- SalesInvoice.Status: 3 validata.
ALTER TABLE sales.SalesInvoice ADD CollectedAmount decimal(19,2) NULL CONSTRAINT DF_SI_Collected DEFAULT (0);
GO
UPDATE sales.SalesInvoice SET CollectedAmount = 0 WHERE IsReversal = 1 OR [Status] <> 3;
GO
CREATE INDEX IX_SalesInvoice_CollectedMissing ON sales.SalesInvoice (CompanyId, Id) WHERE CollectedAmount IS NULL;
GO
CREATE TYPE sales.InvoiceCollectedList AS TABLE (InvoiceId bigint NOT NULL PRIMARY KEY, CollectedAmount decimal(19,2) NOT NULL);
GO
