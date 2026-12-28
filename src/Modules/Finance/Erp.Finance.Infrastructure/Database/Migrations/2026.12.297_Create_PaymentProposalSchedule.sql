-- (02.02, F5 4.3; R251) Ratele alese in Scadentar pentru o propunere de plata: la generarea ordinelor se verifica ele, nu tot ce e scadent la factura.
-- O factura fara niciun rand aici intra cu ratele scadente pana la data-limita a propunerii.
CREATE TABLE fin.PaymentProposalSchedule (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PaymentProposalSchedule PRIMARY KEY,
    PaymentProposalId   int                  NOT NULL CONSTRAINT FK_PaymentProposalSchedule_PaymentProposal REFERENCES fin.PaymentProposal (Id),
    OpenItemScheduleId  bigint               NOT NULL CONSTRAINT FK_PaymentProposalSchedule_OpenItemSchedule REFERENCES fin.OpenItemSchedule (Id),
    CreatedAt           datetime2(3)         NOT NULL CONSTRAINT DF_PaymentProposalSchedule_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy           int                  NOT NULL,
    ModifiedAt          datetime2(3)         NULL,
    ModifiedBy          int                  NULL,
    RowVersion          rowversion           NOT NULL,
    CONSTRAINT UQ_PaymentProposalSchedule_PaymentProposalId_OpenItemScheduleId UNIQUE (PaymentProposalId, OpenItemScheduleId)
);
CREATE INDEX IX_PaymentProposalSchedule_OpenItemScheduleId ON fin.PaymentProposalSchedule (OpenItemScheduleId);
