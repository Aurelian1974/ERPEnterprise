-- 02.15 M4 Operatiile, pasul M4.2: documentul de modificare a valorii (M4 3.2, MVM), comun modernizarii (M4.2), deprecierii (M4.3), reevaluarii
-- (M4.4, M4.5), estimarilor si reclasificarii (M4.6). Felul documentului (ChangeKind) il da comportamentul tranzactiei.

-- Antetul. Status: 1 Ciorna · 3 Validat · 8 Stornat · 9 Anulat (M4 2 regula 1). EffectiveMonth: prima zi a lunii de la care se aplica planul nou.
-- ConstructionId: investitia in curs decontata de modernizarea manuala (MVM-MODM, grupul SETTLE_CIP); fara ea, sursa e productia proprie.
CREATE TABLE fa.AssetValueChange (
    Id                   bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetValueChange PRIMARY KEY,
    CompanyId            int               NOT NULL CONSTRAINT FK_AssetValueChange_Company REFERENCES core.Company(Id),
    TransactionTypeId    int               NOT NULL CONSTRAINT FK_AssetValueChange_TransactionType REFERENCES core.TransactionType(Id),
    ChangeKind           varchar(20)       NOT NULL CONSTRAINT CK_AssetValueChange_Kind
                                           CHECK (ChangeKind IN ('IMPROVEMENT', 'IMPAIRMENT', 'IMPAIRMENT_REVERSAL', 'REVALUATION', 'ESTIMATE', 'RECLASS')),
    Number               nvarchar(30)      NULL,
    NumberKey            AS UPPER(Number) PERSISTED,
    DocumentDate         date              NOT NULL,
    EffectiveMonth       date              NOT NULL,
    ReasonId             int               NULL CONSTRAINT FK_AssetValueChange_Reason REFERENCES fa.AssetReason(Id),
    ConstructionId       bigint            NULL CONSTRAINT FK_AssetValueChange_Construction REFERENCES fa.ConstructionInProgress(Id),
    Status               tinyint           NOT NULL CONSTRAINT DF_AssetValueChange_Status DEFAULT (1)
                                           CONSTRAINT CK_AssetValueChange_Status CHECK (Status IN (1, 3, 8, 9)),
    Notes                nvarchar(1000)    NULL,
    ValidatedAt          datetime2(3)      NULL,
    ValidatedBy          int               NULL,
    ReversalDate         date              NULL,
    ReversalReason       nvarchar(500)     NULL,
    ReversedAt           datetime2(3)      NULL,
    ReversedBy           int               NULL,
    CreatedAt            datetime2(3)      NOT NULL CONSTRAINT DF_AssetValueChange_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy            int               NOT NULL,
    ModifiedAt           datetime2(3)      NULL,
    ModifiedBy           int               NULL,
    RowVersion           rowversion        NOT NULL,
    CONSTRAINT CK_AssetValueChange_Effective CHECK (DAY(EffectiveMonth) = 1),
    CONSTRAINT CK_AssetValueChange_Number CHECK (Status IN (1, 9) OR Number IS NOT NULL),
    CONSTRAINT CK_AssetValueChange_Reversal CHECK (Status <> 8 OR ReversalDate IS NOT NULL)
);
CREATE UNIQUE INDEX UX_AssetValueChange_Company_Number ON fa.AssetValueChange (CompanyId, NumberKey) WHERE Number IS NOT NULL;
CREATE INDEX IX_AssetValueChange_Company_Effective ON fa.AssetValueChange (CompanyId, EffectiveMonth);
CREATE INDEX IX_AssetValueChange_TransactionType ON fa.AssetValueChange (TransactionTypeId);
CREATE INDEX IX_AssetValueChange_Reason ON fa.AssetValueChange (ReasonId) WHERE ReasonId IS NOT NULL;
CREATE INDEX IX_AssetValueChange_Construction ON fa.AssetValueChange (ConstructionId) WHERE ConstructionId IS NOT NULL;
GO

-- O linie: fisa, regimul (NULL = toate regimurile fisei), suma (valoarea modernizarii, valoarea recuperabila sau justa, dupa fel), durata ramasa noua
-- (luni de la luna efectului), varianta componenta noua (doar BOOK si IFRS; ComponentAssetId = fisa creata la validare), linia sursa (factura, M4.2)
-- si valorile noi ale estimarilor si reclasificarii (M4.6). PriorAssetStatus: starea fisei inainte de validare, refacuta la stornare.
CREATE TABLE fa.AssetValueChangeLine (
    Id                        bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetValueChangeLine PRIMARY KEY,
    AssetValueChangeId        bigint            NOT NULL CONSTRAINT FK_AssetValueChangeLine_Document REFERENCES fa.AssetValueChange(Id),
    LineNumber                smallint          NOT NULL,
    AssetId                   bigint            NOT NULL CONSTRAINT FK_AssetValueChangeLine_Asset REFERENCES fa.Asset(Id),
    BookCode                  varchar(4)        NULL CONSTRAINT FK_AssetValueChangeLine_Book REFERENCES fa.AssetBookType(Code),
    Amount                    decimal(19,4)     NULL,
    RemainingLifeMonths       smallint          NULL CONSTRAINT CK_AssetValueChangeLine_Life CHECK (RemainingLifeMonths > 0),
    AsComponent               bit               NOT NULL CONSTRAINT DF_AssetValueChangeLine_AsComponent DEFAULT (0),
    ComponentName             nvarchar(200)     NULL,
    ComponentAssetId          bigint            NULL CONSTRAINT FK_AssetValueChangeLine_Component REFERENCES fa.Asset(Id),
    SourceDocumentType        varchar(40)       NULL,
    SourceDocumentId          bigint            NULL,
    SourceLineId              bigint            NULL,
    NewAssetGroupId           int               NULL CONSTRAINT FK_AssetValueChangeLine_NewGroup REFERENCES fa.AssetGroup(Id),
    NewDepreciationProfileId  int               NULL CONSTRAINT FK_AssetValueChangeLine_NewProfile REFERENCES fa.DepreciationProfile(Id),
    NewSalvageValue           decimal(19,4)     NULL CONSTRAINT CK_AssetValueChangeLine_Salvage CHECK (NewSalvageValue >= 0),
    NewUnitsTotal             decimal(19,4)     NULL CONSTRAINT CK_AssetValueChangeLine_Units CHECK (NewUnitsTotal > 0),
    PriorAssetStatus          tinyint           NULL,
    Notes                     nvarchar(400)     NULL,
    CONSTRAINT CK_AssetValueChangeLine_Source CHECK ((SourceDocumentType IS NULL AND SourceDocumentId IS NULL AND SourceLineId IS NULL)
        OR (SourceDocumentType IS NOT NULL AND SourceDocumentId IS NOT NULL))
);
CREATE UNIQUE INDEX UX_AssetValueChangeLine_Doc_LineNumber ON fa.AssetValueChangeLine (AssetValueChangeId, LineNumber);
CREATE INDEX IX_AssetValueChangeLine_Asset_Book ON fa.AssetValueChangeLine (AssetId, BookCode);
CREATE INDEX IX_AssetValueChangeLine_Book ON fa.AssetValueChangeLine (BookCode) WHERE BookCode IS NOT NULL;
CREATE INDEX IX_AssetValueChangeLine_Component ON fa.AssetValueChangeLine (ComponentAssetId) WHERE ComponentAssetId IS NOT NULL;
CREATE INDEX IX_AssetValueChangeLine_Source ON fa.AssetValueChangeLine (SourceDocumentType, SourceDocumentId, SourceLineId) WHERE SourceDocumentType IS NOT NULL;
CREATE INDEX IX_AssetValueChangeLine_NewGroup ON fa.AssetValueChangeLine (NewAssetGroupId) WHERE NewAssetGroupId IS NOT NULL;
CREATE INDEX IX_AssetValueChangeLine_NewProfile ON fa.AssetValueChangeLine (NewDepreciationProfileId) WHERE NewDepreciationProfileId IS NOT NULL;
GO

-- Estimarile unui regim inainte si dupa validare (durata, profilul, valoarea reziduala, unitatile), ca stornarea sa le refaca exact.
CREATE TABLE fa.AssetValueChangeBook (
    Id                        bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetValueChangeBook PRIMARY KEY,
    AssetValueChangeLineId    bigint            NOT NULL CONSTRAINT FK_AssetValueChangeBook_Line REFERENCES fa.AssetValueChangeLine(Id),
    AssetBookId               bigint            NOT NULL CONSTRAINT FK_AssetValueChangeBook_AssetBook REFERENCES fa.AssetBook(Id),
    OldUsefulLifeMonths       smallint          NOT NULL,
    NewUsefulLifeMonths       smallint          NOT NULL,
    OldDepreciationProfileId  int               NOT NULL CONSTRAINT FK_AssetValueChangeBook_OldProfile REFERENCES fa.DepreciationProfile(Id),
    OldSalvageValue           decimal(19,4)     NOT NULL,
    OldUnitsTotal             decimal(19,4)     NULL
);
CREATE UNIQUE INDEX UX_AssetValueChangeBook_Line_Book ON fa.AssetValueChangeBook (AssetValueChangeLineId, AssetBookId);
CREATE INDEX IX_AssetValueChangeBook_AssetBook ON fa.AssetValueChangeBook (AssetBookId);
CREATE INDEX IX_AssetValueChangeBook_OldProfile ON fa.AssetValueChangeBook (OldDepreciationProfileId);
GO

CREATE TYPE fa.AssetValueChangeLineList AS TABLE (
    LineNumber                smallint       NOT NULL PRIMARY KEY,
    AssetId                   bigint         NOT NULL,
    BookCode                  varchar(4)     NULL,
    Amount                    decimal(19,4)  NULL,
    RemainingLifeMonths       smallint       NULL,
    AsComponent               bit            NOT NULL,
    ComponentName             nvarchar(200)  NULL,
    SourceDocumentType        varchar(40)    NULL,
    SourceDocumentId          bigint         NULL,
    SourceLineId              bigint         NULL,
    NewAssetGroupId           int            NULL,
    NewDepreciationProfileId  int            NULL,
    NewSalvageValue           decimal(19,4)  NULL,
    NewUnitsTotal             decimal(19,4)  NULL,
    Notes                     nvarchar(400)  NULL
);
GO
