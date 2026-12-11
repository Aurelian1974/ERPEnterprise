-- 02.15 M6 Obiectele de inventar in folosinta, pasul M6.5 (M6 3.4, decizia 8): confirmarea primirii de catre persoana, in „Bunurile mele”. O confirmare
-- pe pozitie si pe an (la dare si anual, la inventariere, M7); fisa pe persoana arata ultima confirmare.

CREATE TABLE fa.InUseReceiptConfirmation (
    Id             bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InUseReceiptConfirmation PRIMARY KEY,
    CompanyId      int           NOT NULL CONSTRAINT FK_InUseReceiptConfirmation_Company REFERENCES core.Company(Id),
    InUseRecordId  bigint        NOT NULL CONSTRAINT FK_InUseReceiptConfirmation_Record REFERENCES fa.InUseRecord(Id),
    EmployeeId     int           NOT NULL CONSTRAINT FK_InUseReceiptConfirmation_Employee REFERENCES core.Employee(Id),
    ConfirmYear    smallint      NOT NULL,
    ConfirmedOn    date          NOT NULL,
    ConfirmedAt    datetime2(3)  NOT NULL CONSTRAINT DF_InUseReceiptConfirmation_ConfirmedAt DEFAULT (SYSUTCDATETIME()),
    ConfirmedBy    int           NOT NULL CONSTRAINT FK_InUseReceiptConfirmation_User REFERENCES core.[User](Id)
);
CREATE UNIQUE INDEX UX_InUseReceiptConfirmation_Record_Year ON fa.InUseReceiptConfirmation (InUseRecordId, ConfirmYear);
CREATE INDEX IX_InUseReceiptConfirmation_Employee ON fa.InUseReceiptConfirmation (EmployeeId);
CREATE INDEX IX_InUseReceiptConfirmation_Company ON fa.InUseReceiptConfirmation (CompanyId);
GO
