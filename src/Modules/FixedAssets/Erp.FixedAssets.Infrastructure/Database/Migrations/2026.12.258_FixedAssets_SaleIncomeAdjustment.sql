-- Nota de credit valorica pe factura FV-MF (decizia D4 a responsabilului proiectului, plan 5.3, punctul 4; 13.12.2026): diferenta de pret ajusteaza
-- venitul iesirii IMF-VZ, deci rezultatul cedarii, fara a atinge fisa. Un rand pe linia notei de credit; suma e in lei, negativa la o reducere de pret.
-- Nota de credit e a Vanzarilor: CreditNoteId si CreditNoteLineId fara cheie straina.
CREATE TYPE fa.AssetSaleIncomeAdjustmentList AS TABLE (
    CreditNoteLineId  bigint         NOT NULL PRIMARY KEY,
    AssetId           bigint         NOT NULL,
    Amount            decimal(19,2)  NOT NULL
);
GO

CREATE TABLE fa.AssetDisposalIncomeAdjustment (
    Id                   bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetDisposalIncomeAdjustment PRIMARY KEY,
    AssetDisposalLineId  bigint            NOT NULL CONSTRAINT FK_AssetDisposalIncomeAdjustment_Line REFERENCES fa.AssetDisposalLine(Id),
    CreditNoteId         bigint            NOT NULL,
    CreditNoteLineId     bigint            NOT NULL,
    AdjustmentDate       date              NOT NULL,
    Amount               decimal(19,2)     NOT NULL,
    CreatedAt            datetime2(3)      NOT NULL CONSTRAINT DF_AssetDisposalIncomeAdjustment_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy            int               NOT NULL CONSTRAINT FK_AssetDisposalIncomeAdjustment_User REFERENCES core.[User](Id)
);
CREATE UNIQUE INDEX UX_AssetDisposalIncomeAdjustment_CreditLine ON fa.AssetDisposalIncomeAdjustment (CreditNoteLineId);
CREATE INDEX IX_AssetDisposalIncomeAdjustment_Line ON fa.AssetDisposalIncomeAdjustment (AssetDisposalLineId) INCLUDE (AdjustmentDate, Amount);
CREATE INDEX IX_AssetDisposalIncomeAdjustment_User ON fa.AssetDisposalIncomeAdjustment (CreatedBy);
GO
