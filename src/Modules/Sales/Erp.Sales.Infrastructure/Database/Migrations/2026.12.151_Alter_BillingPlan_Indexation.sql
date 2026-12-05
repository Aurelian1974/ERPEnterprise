-- Vanzari V5.7 (02.03, V5 3.6): indexarea planurilor de facturare dupa cursul unei valute (Indexation = 3, cu valuta si cursul de referinta al ultimei
-- indexari) si dupa indicele preturilor de consum introdus anual (sales.ConsumerPriceIndex); istoricul indexarilor primeste sursa 4 (curs) si referinta.

ALTER TABLE sales.BillingPlan ADD
    IndexationCurrency char(3)       NULL CONSTRAINT FK_BillingPlan_IndexCurrency REFERENCES core.Currency (Code),
    IndexationBaseRate decimal(19,6) NULL;
GO

ALTER TABLE sales.BillingPlan DROP CONSTRAINT CK_BillingPlan;
GO

ALTER TABLE sales.BillingPlan ADD CONSTRAINT CK_BillingPlan CHECK (Frequency BETWEEN 1 AND 4 AND IntervalCount BETWEEN 1 AND 60 AND BillingDay BETWEEN 0 AND 28
    AND BillingMode IN (1, 2) AND Indexation IN (0, 1, 2, 3) AND [Status] IN (1, 3, 4, 5) AND (EndDate IS NULL OR EndDate >= StartDate)
    AND (Indexation <> 1 OR IndexationPct IS NOT NULL) AND (Indexation <> 3 OR IndexationCurrency IS NOT NULL)
    AND (IndexationBaseRate IS NULL OR IndexationBaseRate > 0) AND ([Status] = 1 OR Number IS NOT NULL));
GO

-- Source: 1 procent fix · 2 IPC · 3 manual · 4 curs. Reference: de unde vine procentul („IPC 2026”, „EUR 4,976000 → 5,089000”).
ALTER TABLE sales.BillingPlanIndexation DROP CONSTRAINT CK_BPI;
GO

ALTER TABLE sales.BillingPlanIndexation ADD Reference nvarchar(60) NULL;
GO

ALTER TABLE sales.BillingPlanIndexation ADD CONSTRAINT CK_BPI CHECK (Source IN (1, 2, 3, 4) AND Pct > -100);
GO

-- Indicele preturilor de consum (INS), introdus o data pe an: procentul anual al anului dat (4,9 = preturile au crescut cu 4,9 %). E al instalarii, nu al
-- firmei: indicele e national. Planurile cu Indexation = 2 il aplica la aniversarea din anul urmator.
CREATE TABLE sales.ConsumerPriceIndex (
    Id         int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ConsumerPriceIndex PRIMARY KEY,
    [Year]     smallint       NOT NULL,
    Pct        decimal(9,4)   NOT NULL,
    CreatedAt  datetime2(3)   NOT NULL CONSTRAINT DF_ConsumerPriceIndex_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy  int            NOT NULL,
    ModifiedAt datetime2(3)   NULL,
    ModifiedBy int            NULL,
    RowVersion rowversion     NOT NULL,
    CONSTRAINT UQ_ConsumerPriceIndex_Year UNIQUE ([Year]),
    CONSTRAINT CK_ConsumerPriceIndex CHECK ([Year] BETWEEN 2000 AND 2100 AND Pct > -100)
);
GO
