-- Vanzari V5.2 (02.03, V5 3.3, 3.5, 3.6, 4.1–4.6, 7): planurile de facturare recurenta (seria PR) cu liniile si istoricul indexarilor, rularile facturarii in
-- masa cu rezultatul pe factura, legatura facturii cu perioada planului (o singura factura pe perioada, 52540), cu comanda avansului si cu raportul de consum
-- (o singura factura pe raport), plus impartirea lunii pe decade la gruparea „pe luna” a clientului.

-- Planul: Frequency 1 lunar · 2 trimestrial · 3 anual · 4 la fiecare IntervalCount luni. BillingDay 0 = ultima zi a lunii, altfel 1–28. BillingMode 1 in avans
-- (perioada care incepe) · 2 la sfarsit (perioada incheiata). Indexation 0 fara · 1 procent fix anual (IndexationPct) · 2 indicele preturilor de consum (INS,
-- introdus anual). Status 1 Ciorna · 3 Activ · 5 Suspendat (cu motiv) · 4 Incheiat. NextPeriodStart = inceputul perioadei urmatoare de facturat.
CREATE TABLE sales.BillingPlan (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_BillingPlan PRIMARY KEY,
    CompanyId          int            NOT NULL CONSTRAINT FK_BillingPlan_Company REFERENCES core.Company (Id),
    NumberSeriesId     int            NULL     CONSTRAINT FK_BillingPlan_Series REFERENCES core.NumberSeries (Id),
    Number             nvarchar(30)   NULL,
    PartnerId          int            NOT NULL CONSTRAINT FK_BillingPlan_Partner REFERENCES core.Partner (Id),
    ContractRef        nvarchar(50)   NULL,
    CurrencyCode       char(3)        NOT NULL CONSTRAINT FK_BillingPlan_Currency REFERENCES core.Currency (Code),
    Frequency          tinyint        NOT NULL,
    IntervalCount      tinyint        NOT NULL CONSTRAINT DF_BillingPlan_Interval DEFAULT (1),
    BillingDay         tinyint        NOT NULL CONSTRAINT DF_BillingPlan_Day DEFAULT (1),
    BillingMode        tinyint        NOT NULL CONSTRAINT DF_BillingPlan_Mode DEFAULT (1),
    StartDate          date           NOT NULL,
    EndDate            date           NULL,
    NextPeriodStart    date           NULL,
    NextBillingDate    date           NULL,
    LastBilledPeriodEnd date          NULL,
    Indexation         tinyint        NOT NULL CONSTRAINT DF_BillingPlan_Indexation DEFAULT (0),
    IndexationPct      decimal(9,4)   NULL,
    NextIndexationDate date           NULL,
    AutoValidate       bit            NOT NULL CONSTRAINT DF_BillingPlan_AutoValidate DEFAULT (0),
    PaymentTermDays    smallint       NULL,
    PaymentMethodId    int            NULL     CONSTRAINT FK_BillingPlan_PayMethod REFERENCES core.PaymentMethod (Id),
    CostCenterId       int            NULL,
    ProjectId          int            NULL,
    Notes              nvarchar(500)  NULL,
    SuspendReason      nvarchar(300)  NULL,
    [Status]           tinyint        NOT NULL CONSTRAINT DF_BillingPlan_Status DEFAULT (1),
    CreatedAt          datetime2(3)   NOT NULL CONSTRAINT DF_BillingPlan_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy          int            NOT NULL,
    ModifiedAt         datetime2(3)   NULL,
    ModifiedBy         int            NULL,
    RowVersion         rowversion     NOT NULL,
    NumberKey          AS UPPER(Number) PERSISTED,
    CONSTRAINT CK_BillingPlan CHECK (Frequency BETWEEN 1 AND 4 AND IntervalCount BETWEEN 1 AND 60 AND BillingDay BETWEEN 0 AND 28 AND BillingMode IN (1, 2)
        AND Indexation IN (0, 1, 2) AND [Status] IN (1, 3, 4, 5) AND (EndDate IS NULL OR EndDate >= StartDate)
        AND (Indexation <> 1 OR IndexationPct IS NOT NULL) AND ([Status] = 1 OR Number IS NOT NULL))
);
CREATE UNIQUE INDEX UX_BillingPlan_Number ON sales.BillingPlan (CompanyId, NumberSeriesId, Number) WHERE Number IS NOT NULL;
CREATE INDEX IX_BillingPlan_Due ON sales.BillingPlan (CompanyId, [Status], NextBillingDate);
CREATE INDEX IX_BillingPlan_Partner ON sales.BillingPlan (CompanyId, PartnerId);
CREATE INDEX IX_BillingPlan_NumberKey ON sales.BillingPlan (CompanyId, NumberKey);
GO

-- Linia planului: articol nestocabil sau serviciu (52541), cu textul care accepta {perioada}, cantitatea, pretul si cota; valabila intre ValidFrom si ValidTo.
CREATE TABLE sales.BillingPlanLine (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_BillingPlanLine PRIMARY KEY,
    PlanId        bigint         NOT NULL CONSTRAINT FK_BPL_Plan REFERENCES sales.BillingPlan (Id),
    [LineNo]      smallint       NOT NULL,
    ItemVariantId int            NULL     CONSTRAINT FK_BPL_Variant REFERENCES core.ItemVariant (Id),
    LineText      nvarchar(300)  NULL,
    UomId         int            NOT NULL CONSTRAINT FK_BPL_Uom REFERENCES core.UnitOfMeasure (Id),
    Qty           decimal(19,6)  NOT NULL,
    UnitPrice     decimal(19,6)  NOT NULL,
    VatRateId     int            NOT NULL CONSTRAINT FK_BPL_Vat REFERENCES core.VatRate (Id),
    ValidFrom     date           NULL,
    ValidTo       date           NULL,
    CostCenterId  int            NULL,
    ProjectId     int            NULL,
    CONSTRAINT UQ_BPL UNIQUE (PlanId, [LineNo]),
    CONSTRAINT CK_BPL CHECK (Qty > 0 AND UnitPrice >= 0 AND (ItemVariantId IS NOT NULL OR LineText IS NOT NULL)
        AND (ValidTo IS NULL OR ValidFrom IS NULL OR ValidTo >= ValidFrom))
);
GO

-- Istoricul indexarilor (V5 3.6): procentul aplicat preturilor liniilor de la data data, cu valoarea lunara inainte si dupa. Source 1 procent fix · 2 IPC · 3 manual.
CREATE TABLE sales.BillingPlanIndexation (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_BillingPlanIndexation PRIMARY KEY,
    PlanId        bigint         NOT NULL CONSTRAINT FK_BPI_Plan REFERENCES sales.BillingPlan (Id),
    EffectiveFrom date           NOT NULL,
    Pct           decimal(9,4)   NOT NULL,
    Source        tinyint        NOT NULL,
    AmountBefore  decimal(19,4)  NOT NULL,
    AmountAfter   decimal(19,4)  NOT NULL,
    CreatedAt     datetime2(3)   NOT NULL CONSTRAINT DF_BPI_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy     int            NOT NULL,
    CONSTRAINT CK_BPI CHECK (Source IN (1, 2, 3) AND Pct > -100)
);
CREATE INDEX IX_BPI_Plan ON sales.BillingPlanIndexation (PlanId, EffectiveFrom);
GO

-- Rularea facturarii in masa (V5 3.5): filtrele, utilizatorul, durata si rezultatul; Status 1 in curs · 3 incheiata.
CREATE TABLE sales.MassInvoicingRun (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_MassInvoicingRun PRIMARY KEY,
    CompanyId     int            NOT NULL CONSTRAINT FK_MIR_Company REFERENCES core.Company (Id),
    UpToDate      date           NOT NULL,
    Filters       nvarchar(1000) NULL,
    AutoValidate  bit            NOT NULL,
    IsAutomatic   bit            NOT NULL CONSTRAINT DF_MIR_Automatic DEFAULT (0),
    [Status]      tinyint        NOT NULL CONSTRAINT DF_MIR_Status DEFAULT (1),
    InvoiceCount  int            NOT NULL CONSTRAINT DF_MIR_Invoices DEFAULT (0),
    FailedCount   int            NOT NULL CONSTRAINT DF_MIR_Failed DEFAULT (0),
    TotalAmountRon decimal(19,4) NOT NULL CONSTRAINT DF_MIR_Total DEFAULT (0),
    StartedAt     datetime2(3)   NOT NULL CONSTRAINT DF_MIR_StartedAt DEFAULT (sysutcdatetime()),
    StartedBy     int            NOT NULL,
    FinishedAt    datetime2(3)   NULL,
    CONSTRAINT CK_MIR CHECK ([Status] IN (1, 3))
);
CREATE INDEX IX_MIR_Company ON sales.MassInvoicingRun (CompanyId, StartedAt);
GO

-- Factura propusa a rularii: grupul (clientul, moneda, luna, cheia gruparii), avizele lui, factura creata; Status 1 propusa · 2 creata (ciorna) · 3 validata
-- · 5 esuata (codul si mesajul erorii).
CREATE TABLE sales.MassInvoicingRunItem (
    Id           bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_MassInvoicingRunItem PRIMARY KEY,
    RunId        bigint         NOT NULL CONSTRAINT FK_MIRI_Run REFERENCES sales.MassInvoicingRun (Id),
    Seq          int            NOT NULL,
    GroupKey     nvarchar(200)  NOT NULL,
    PartnerId    int            NOT NULL CONSTRAINT FK_MIRI_Partner REFERENCES core.Partner (Id),
    CurrencyCode char(3)        NOT NULL,
    NoteIds      nvarchar(max)  NOT NULL,
    NoteCount    int            NOT NULL,
    Amount       decimal(19,4)  NOT NULL,
    InvoiceId    bigint         NULL     CONSTRAINT FK_MIRI_Invoice REFERENCES sales.SalesInvoice (Id),
    [Status]     tinyint        NOT NULL CONSTRAINT DF_MIRI_Status DEFAULT (1),
    ErrorCode    varchar(60)    NULL,
    ErrorMessage nvarchar(500)  NULL,
    CONSTRAINT UQ_MIRI UNIQUE (RunId, Seq),
    CONSTRAINT CK_MIRI CHECK ([Status] IN (1, 2, 3, 5))
);
CREATE INDEX IX_MIRI_Invoice ON sales.MassInvoicingRunItem (InvoiceId) WHERE InvoiceId IS NOT NULL;
GO

-- Factura: perioada planului (o factura pe perioada, 52540), comanda avansului (FV-AVS) si raportul de consum (FV-CSG, o factura pe raport).
ALTER TABLE sales.SalesInvoice ADD
    BillingPeriodFrom   date   NULL,
    BillingPeriodTo     date   NULL,
    AdvanceOrderId      bigint NULL CONSTRAINT FK_SI_AdvanceOrder REFERENCES sales.SalesOrder (Id),
    ConsignmentReportId bigint NULL CONSTRAINT FK_SI_ConsignmentReport REFERENCES sales.ConsignmentReport (Id);
GO
ALTER TABLE sales.SalesInvoice ADD CONSTRAINT FK_SI_Plan FOREIGN KEY (BillingPlanId) REFERENCES sales.BillingPlan (Id);
ALTER TABLE sales.SalesInvoice ADD CONSTRAINT CK_SI_BillingPeriod CHECK ((BillingPlanId IS NULL AND BillingPeriodFrom IS NULL)
    OR (BillingPlanId IS NOT NULL AND BillingPeriodFrom IS NOT NULL AND BillingPeriodTo >= BillingPeriodFrom));
CREATE UNIQUE INDEX UX_SI_BillingPeriod ON sales.SalesInvoice (BillingPlanId, BillingPeriodFrom) WHERE BillingPlanId IS NOT NULL;
CREATE UNIQUE INDEX UX_SI_ConsignmentReport ON sales.SalesInvoice (ConsignmentReportId) WHERE ConsignmentReportId IS NOT NULL;
CREATE INDEX IX_SI_AdvanceOrder ON sales.SalesInvoice (AdvanceOrderId) WHERE AdvanceOrderId IS NOT NULL;
ALTER TABLE sales.SalesInvoiceLine ADD CONSTRAINT FK_SIL_PlanLine FOREIGN KEY (BillingPlanLineId) REFERENCES sales.BillingPlanLine (Id);
ALTER TABLE sales.SalesInvoiceLine ADD CONSTRAINT FK_SIL_ConsignmentLine FOREIGN KEY (ConsignmentReportLineId) REFERENCES sales.ConsignmentReportLine (Id);
GO

-- Gruparea „pe luna” cu decada configurabila (V5 3.5): zilele dupa care se inchide o parte a lunii (de exemplu „10,20”); gol = luna intreaga.
ALTER TABLE sales.CustomerTerms ADD InvoiceSplitDays varchar(20) NULL;
GO
