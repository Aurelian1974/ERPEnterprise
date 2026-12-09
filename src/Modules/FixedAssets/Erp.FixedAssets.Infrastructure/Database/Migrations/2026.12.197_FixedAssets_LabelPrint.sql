-- 02.15 M2.7g Etichetele (M2 3.10): fiecare tiparire de etichete se jurnalizeaza pe fisa (de cine, cate, in ce format, prima tiparire sau retiparire).

CREATE TABLE fa.AssetLabelPrint (
    Id             bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetLabelPrint PRIMARY KEY,
    CompanyId      int               NOT NULL CONSTRAINT FK_AssetLabelPrint_Company REFERENCES core.Company(Id),
    AssetId        bigint            NOT NULL CONSTRAINT FK_AssetLabelPrint_Asset REFERENCES fa.Asset(Id),
    LabelFormatId  int               NOT NULL CONSTRAINT FK_AssetLabelPrint_LabelFormat REFERENCES fa.LabelFormat(Id),
    OutputKind     tinyint           NOT NULL CONSTRAINT CK_AssetLabelPrint_Output CHECK (OutputKind IN (1, 2)),
    Copies         smallint          NOT NULL CONSTRAINT CK_AssetLabelPrint_Copies CHECK (Copies BETWEEN 1 AND 100),
    IsReprint      bit               NOT NULL,
    PrintedAt      datetime2(3)      NOT NULL CONSTRAINT DF_AssetLabelPrint_PrintedAt DEFAULT (SYSUTCDATETIME()),
    PrintedBy      int               NOT NULL CONSTRAINT FK_AssetLabelPrint_User REFERENCES core.[User](Id)
);
CREATE INDEX IX_AssetLabelPrint_Asset ON fa.AssetLabelPrint (AssetId, PrintedAt);
CREATE INDEX IX_AssetLabelPrint_Company ON fa.AssetLabelPrint (CompanyId);
CREATE INDEX IX_AssetLabelPrint_LabelFormat ON fa.AssetLabelPrint (LabelFormatId);
CREATE INDEX IX_AssetLabelPrint_User ON fa.AssetLabelPrint (PrintedBy);
GO

-- Lista fiselor alese pentru etichete (SP-05).
CREATE TYPE fa.AssetIdList AS TABLE (
    Id  bigint  NOT NULL PRIMARY KEY
);
GO
