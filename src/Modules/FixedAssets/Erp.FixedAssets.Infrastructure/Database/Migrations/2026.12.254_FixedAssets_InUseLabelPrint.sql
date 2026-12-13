-- Etichetele obiectelor de inventar (02.15 M7 4.3, pasul M7.7a; plan 5.1, E9b; decizia responsabilului proiectului din 13.12.2026): acelasi format ca la
-- mijloacele fixe, cu codul pozitiei (numarul individual, altfel codul articolului, ca in lista de inventar). Jurnalul tiparirilor scoate pozitia din
-- coada etichetelor de reinnoit.
CREATE TYPE fa.InUseRecordIdList AS TABLE (
    Id  bigint  NOT NULL PRIMARY KEY
);
GO

CREATE TABLE fa.InUseLabelPrint (
    Id             bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_InUseLabelPrint PRIMARY KEY,
    CompanyId      int               NOT NULL CONSTRAINT FK_InUseLabelPrint_Company REFERENCES core.Company(Id),
    InUseRecordId  bigint            NOT NULL CONSTRAINT FK_InUseLabelPrint_Record REFERENCES fa.InUseRecord(Id),
    LabelFormatId  int               NOT NULL CONSTRAINT FK_InUseLabelPrint_LabelFormat REFERENCES fa.LabelFormat(Id),
    OutputKind     tinyint           NOT NULL CONSTRAINT CK_InUseLabelPrint_Output CHECK (OutputKind IN (1, 2)),
    Copies         smallint          NOT NULL CONSTRAINT CK_InUseLabelPrint_Copies CHECK (Copies BETWEEN 1 AND 100),
    IsReprint      bit               NOT NULL,
    PrintedAt      datetime2(3)      NOT NULL CONSTRAINT DF_InUseLabelPrint_PrintedAt DEFAULT (SYSUTCDATETIME()),
    PrintedBy      int               NOT NULL CONSTRAINT FK_InUseLabelPrint_User REFERENCES core.[User](Id)
);
CREATE INDEX IX_InUseLabelPrint_Record ON fa.InUseLabelPrint (InUseRecordId, PrintedAt);
CREATE INDEX IX_InUseLabelPrint_Company ON fa.InUseLabelPrint (CompanyId);
CREATE INDEX IX_InUseLabelPrint_LabelFormat ON fa.InUseLabelPrint (LabelFormatId);
CREATE INDEX IX_InUseLabelPrint_User ON fa.InUseLabelPrint (PrintedBy);
GO
