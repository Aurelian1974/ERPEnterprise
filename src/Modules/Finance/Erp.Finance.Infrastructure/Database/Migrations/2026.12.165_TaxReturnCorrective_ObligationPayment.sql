-- 02.02 Contabilitate, C4.2b (RAMAS 1.30): rectificativele si platile obligatiilor fiscale. O perioada are cel mult o declaratie in lucru
-- (Ciorna, Verificata, Generata: initiala sau rectificativa) si cel mult una depusa in vigoare (Status 4); cea inlocuita de o rectificativa
-- depusa trece in Status 5. Obligatia de plata retine OP-ul propus (F2) si platile care o sting (o plata partiala nu o inchide).
DROP INDEX UX_TaxReturn_Company_Form_Period_Kind ON fin.TaxReturn;
CREATE UNIQUE INDEX UX_TaxReturn_Company_Form_Period_Open ON fin.TaxReturn (CompanyId, FormCode, PeriodFrom) WHERE Status < 4;
CREATE UNIQUE INDEX UX_TaxReturn_Company_Form_Period_InForce ON fin.TaxReturn (CompanyId, FormCode, PeriodFrom) WHERE Status = 4;

ALTER TABLE fin.TaxObligation ADD
    PaymentOrderId  int            NULL CONSTRAINT FK_TaxObligation_PaymentOrder REFERENCES fin.PaymentOrder (Id),
    PaidAmount      decimal(19,2)  NOT NULL CONSTRAINT DF_TaxObligation_PaidAmount DEFAULT (0),
    PaidAt          date           NULL;
GO
CREATE INDEX IX_TaxObligation_PaymentOrderId ON fin.TaxObligation (PaymentOrderId) WHERE PaymentOrderId IS NOT NULL;

CREATE TABLE fin.TaxObligationPayment (
    Id            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_TaxObligationPayment PRIMARY KEY,
    CompanyId     int               NOT NULL CONSTRAINT FK_TaxObligationPayment_Company REFERENCES core.Company (Id),
    ObligationId  int               NOT NULL CONSTRAINT FK_TaxObligationPayment_Obligation REFERENCES fin.TaxObligation (Id),
    DocumentType  varchar(50)       NOT NULL,
    DocumentId    int               NOT NULL,
    Amount        decimal(19,2)     NOT NULL,
    PaymentDate   date              NOT NULL,
    ReversedAt    datetime2(3)      NULL,
    CreatedAt     datetime2(3)      NOT NULL CONSTRAINT DF_TaxObligationPayment_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT UQ_TaxObligationPayment_Obligation_Document UNIQUE (ObligationId, DocumentType, DocumentId),
    CONSTRAINT CK_TaxObligationPayment_Amount CHECK (Amount > 0)
);
CREATE INDEX IX_TaxObligationPayment_Document ON fin.TaxObligationPayment (DocumentId, DocumentType);
CREATE INDEX IX_TaxObligationPayment_CompanyId ON fin.TaxObligationPayment (CompanyId);
