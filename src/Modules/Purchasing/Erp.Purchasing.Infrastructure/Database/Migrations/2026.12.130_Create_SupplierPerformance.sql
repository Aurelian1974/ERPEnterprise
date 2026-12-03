-- Achizitii A7.2 (02.04, A7 3.2, 4.1): instantaneul lunar al performantei furnizorilor (numaratori si numitori, scorul si clasa lunii, inghetat la inchiderea
-- lunii) si propunerile de termen de livrare real.

CREATE TABLE purch.SupplierPerformanceMonth (
    Id                   bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierPerformanceMonth PRIMARY KEY,
    CompanyId            int            NOT NULL CONSTRAINT FK_SPM_Company REFERENCES core.Company (Id),
    PartnerId            int            NOT NULL CONSTRAINT FK_SPM_Partner REFERENCES core.Partner (Id),
    [Month]              date           NOT NULL CONSTRAINT CK_SPM_Month CHECK (DAY([Month]) = 1),
    Deliveries           int            NOT NULL,
    OnTimeDeliveries     int            NOT NULL,
    InFullDeliveries     int            NOT NULL,
    OtifDeliveries       int            NOT NULL,
    ReceivedQtyBase      decimal(19,6)  NOT NULL,
    IssueQtyBase         decimal(19,6)  NOT NULL,
    DiscrepancyReports   int            NOT NULL,
    RejectedLots         int            NOT NULL,
    Recalls              int            NOT NULL,
    InvoicedNetRon       decimal(19,4)  NOT NULL,
    PriceDeviationRon    decimal(19,4)  NOT NULL,
    InvoicesWithOrder    int            NOT NULL,
    InvoicesMatched      int            NOT NULL,
    RfqSent              int            NOT NULL,
    RfqAnswered          int            NOT NULL,
    ConfirmDaysSum       decimal(19,4)  NOT NULL,
    Confirmations        int            NOT NULL,
    LeadTimeDaysWeighted decimal(19,4)  NOT NULL,
    LeadTimeValueRon     decimal(19,4)  NOT NULL,
    Score                decimal(9,4)   NULL,
    Class                tinyint        NOT NULL CONSTRAINT CK_SPM_Class CHECK (Class IN (1, 2, 3, 9)),
    IsFrozen             bit            NOT NULL CONSTRAINT DF_SPM_Frozen DEFAULT (0),
    CalculatedAt         datetime2(3)   NOT NULL,
    CONSTRAINT CK_SPM_Counts CHECK (OnTimeDeliveries <= Deliveries AND InFullDeliveries <= Deliveries AND OtifDeliveries <= Deliveries
                                    AND InvoicesMatched <= InvoicesWithOrder AND RfqAnswered <= RfqSent)
);
CREATE UNIQUE INDEX UX_SPM ON purch.SupplierPerformanceMonth (CompanyId, PartnerId, [Month]);
CREATE INDEX IX_SPM_Month ON purch.SupplierPerformanceMonth (CompanyId, [Month]) INCLUDE (Score, Class, Deliveries);
GO

-- Status: 1 Deschisa, 2 Acceptata, 3 Respinsa.
CREATE TABLE purch.LeadTimeProposal (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_LeadTimeProposal PRIMARY KEY,
    CompanyId     int            NOT NULL CONSTRAINT FK_LeadTimeProposal_Company REFERENCES core.Company (Id),
    PartnerId     int            NOT NULL CONSTRAINT FK_LeadTimeProposal_Partner REFERENCES core.Partner (Id),
    ItemVariantId int            NULL CONSTRAINT FK_LeadTimeProposal_Variant REFERENCES core.ItemVariant (Id),
    DeclaredDays  smallint       NOT NULL,
    ActualDays    decimal(9,2)   NOT NULL,
    ProposedDays  smallint       NOT NULL,
    [Status]      tinyint        NOT NULL CONSTRAINT DF_LeadTimeProposal_Status DEFAULT (1),
    CreatedAt     datetime2(3)   NOT NULL CONSTRAINT DF_LeadTimeProposal_CreatedAt DEFAULT (sysutcdatetime()),
    DecidedBy     int            NULL,
    DecidedAt     datetime2(3)   NULL,
    CONSTRAINT CK_LeadTimeProposal_Status CHECK ([Status] IN (1, 2, 3))
);
CREATE INDEX IX_LeadTimeProposal_Status ON purch.LeadTimeProposal (CompanyId, [Status]);
CREATE UNIQUE INDEX UX_LeadTimeProposal_Open ON purch.LeadTimeProposal (CompanyId, PartnerId) WHERE [Status] = 1 AND ItemVariantId IS NULL;
GO
