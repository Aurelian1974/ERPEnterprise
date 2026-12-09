-- Investitia in curs (02.15 M2 3.5; pasul M2.5a): fisa de lucru INC (numarul din seria INC, grupa de investitii, proiectul, incadrarea propusa, bugetul) si costurile ei
-- (factura de furnizor INC-FF pe grupul CIP_IN, manopera si regia proprie „231.INV = 722”; bonul de consum INC-BC si dobanda vin cu M2.5b). Decontarea e o intrare
-- MFI-INC (fa.AssetIntake) legata pe antetul investitiei (SETTLE_CIP, pe valoare). AccumulatedAmount si SettledAmount se recalculeaza la fiecare cost si decontare.

-- Status: 1 Activa · 2 Decontata partial · 3 Decontata · 9 Anulata (fara costuri active). ProjectId obligatoriu: 231.INV cere proiectul (C1, precizare M2.4).
CREATE TABLE fa.ConstructionInProgress (
    Id                      bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ConstructionInProgress PRIMARY KEY,
    CompanyId               int               NOT NULL CONSTRAINT FK_ConstructionInProgress_Company REFERENCES core.Company(Id),
    TransactionTypeId       int               NOT NULL CONSTRAINT FK_ConstructionInProgress_TransactionType REFERENCES core.TransactionType(Id),
    Number                  nvarchar(30)      NOT NULL,
    NumberKey               AS UPPER(Number) PERSISTED,
    Name                    nvarchar(200)     NOT NULL,
    StartDate               date              NOT NULL,
    AssetGroupId            int               NOT NULL CONSTRAINT FK_ConstructionInProgress_AssetGroup REFERENCES fa.AssetGroup(Id),
    ProjectId               int               NOT NULL CONSTRAINT FK_ConstructionInProgress_Project REFERENCES core.DimensionValue(Id),
    TargetAssetGroupId      int               NULL CONSTRAINT FK_ConstructionInProgress_TargetGroup REFERENCES fa.AssetGroup(Id),
    TargetClassificationId  int               NULL CONSTRAINT FK_ConstructionInProgress_TargetClassification REFERENCES fa.AssetClassification(Id),
    Budget                  decimal(19,2)     NULL CONSTRAINT CK_ConstructionInProgress_Budget CHECK (Budget >= 0),
    AccumulatedAmount       decimal(19,2)     NOT NULL CONSTRAINT DF_ConstructionInProgress_Accumulated DEFAULT (0),
    SettledAmount           decimal(19,2)     NOT NULL CONSTRAINT DF_ConstructionInProgress_Settled DEFAULT (0),
    Status                  tinyint           NOT NULL CONSTRAINT DF_ConstructionInProgress_Status DEFAULT (1)
                                              CONSTRAINT CK_ConstructionInProgress_Status CHECK (Status IN (1, 2, 3, 9)),
    Notes                   nvarchar(1000)    NULL,
    CancelledAt             datetime2(3)      NULL,
    CancelledBy             int               NULL,
    CreatedAt               datetime2(3)      NOT NULL CONSTRAINT DF_ConstructionInProgress_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy               int               NOT NULL,
    ModifiedAt              datetime2(3)      NULL,
    ModifiedBy              int               NULL,
    RowVersion              rowversion        NOT NULL,
    CONSTRAINT CK_ConstructionInProgress_Amounts CHECK (AccumulatedAmount >= 0 AND SettledAmount >= 0 AND SettledAmount <= AccumulatedAmount)
);
CREATE UNIQUE INDEX UX_ConstructionInProgress_Company_Number ON fa.ConstructionInProgress (CompanyId, NumberKey);
CREATE INDEX IX_ConstructionInProgress_Company_Status ON fa.ConstructionInProgress (CompanyId, Status);
CREATE INDEX IX_ConstructionInProgress_TransactionType ON fa.ConstructionInProgress (TransactionTypeId);
CREATE INDEX IX_ConstructionInProgress_AssetGroup ON fa.ConstructionInProgress (AssetGroupId);
CREATE INDEX IX_ConstructionInProgress_Project ON fa.ConstructionInProgress (ProjectId);
CREATE INDEX IX_ConstructionInProgress_TargetGroup ON fa.ConstructionInProgress (TargetAssetGroupId) WHERE TargetAssetGroupId IS NOT NULL;
CREATE INDEX IX_ConstructionInProgress_TargetClassification ON fa.ConstructionInProgress (TargetClassificationId) WHERE TargetClassificationId IS NOT NULL;
GO

-- Un cost al investitiei. CostKind: 1 factura de furnizor (INC-FF, linia facturii pe CIP_IN; contata de factura pe 231.INV) · 2 bon de consum (INC-BC, M2.5b) ·
-- 3 manopera si regia proprie (nota „231.INV = 722”, cu centrul de cost) · 4 dobanda capitalizabila (M2.5b). Status: 2 Activ · 3 Stornat.
CREATE TABLE fa.ConstructionCost (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ConstructionCost PRIMARY KEY,
    ConstructionId      bigint            NOT NULL CONSTRAINT FK_ConstructionCost_Construction REFERENCES fa.ConstructionInProgress(Id),
    TransactionTypeId   int               NOT NULL CONSTRAINT FK_ConstructionCost_TransactionType REFERENCES core.TransactionType(Id),
    CostKind            tinyint           NOT NULL CONSTRAINT CK_ConstructionCost_Kind CHECK (CostKind BETWEEN 1 AND 4),
    CostDate            date              NOT NULL,
    Amount              decimal(19,2)     NOT NULL CONSTRAINT CK_ConstructionCost_Amount CHECK (Amount > 0),
    Qty                 decimal(19,6)     NULL,
    Description         nvarchar(300)     NULL,
    PartnerId           int               NULL CONSTRAINT FK_ConstructionCost_Partner REFERENCES core.Partner(Id),
    CostCenterId        int               NULL CONSTRAINT FK_ConstructionCost_CostCenter REFERENCES core.DimensionValue(Id),
    SourceDocumentType  varchar(40)       NULL,
    SourceDocumentId    bigint            NULL,
    SourceLineId        bigint            NULL,
    SourceDocumentRef   nvarchar(100)     NULL,
    Status              tinyint           NOT NULL CONSTRAINT DF_ConstructionCost_Status DEFAULT (2) CONSTRAINT CK_ConstructionCost_Status CHECK (Status IN (2, 3)),
    ReversalDate        date              NULL,
    ReversalReason      nvarchar(500)     NULL,
    ReversedAt          datetime2(3)      NULL,
    ReversedBy          int               NULL,
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_ConstructionCost_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy           int               NOT NULL,
    RowVersion          rowversion        NOT NULL,
    CONSTRAINT CK_ConstructionCost_Source CHECK ((SourceDocumentType IS NULL AND SourceDocumentId IS NULL) OR (SourceDocumentType IS NOT NULL AND SourceDocumentId IS NOT NULL)),
    CONSTRAINT CK_ConstructionCost_Labor CHECK (CostKind <> 3 OR CostCenterId IS NOT NULL),
    CONSTRAINT CK_ConstructionCost_Reversal CHECK (Status <> 3 OR ReversalDate IS NOT NULL)
);
CREATE INDEX IX_ConstructionCost_Construction ON fa.ConstructionCost (ConstructionId) INCLUDE (Status, Amount);
CREATE INDEX IX_ConstructionCost_TransactionType ON fa.ConstructionCost (TransactionTypeId);
CREATE INDEX IX_ConstructionCost_Partner ON fa.ConstructionCost (PartnerId) WHERE PartnerId IS NOT NULL;
CREATE INDEX IX_ConstructionCost_CostCenter ON fa.ConstructionCost (CostCenterId) WHERE CostCenterId IS NOT NULL;
CREATE INDEX IX_ConstructionCost_Source ON fa.ConstructionCost (SourceDocumentType, SourceLineId) WHERE SourceLineId IS NOT NULL;
GO

-- Tranzactiile de adaugare a costurilor (INC-FF, INC-BC) au ca destinatie costul, nu investitia (precizare M2.5): o destinatie activa nu-si mai schimba legaturile
-- (Nucleu 3.6.2, regula 5), iar investitia primeste costuri luni de zile. Randurile sunt ale modulului (Module = 'fa'); seed-ul le creeaza deja asa pe bazele noi.
UPDATE core.TransactionType
SET DocumentType = 'FixedAssets.ConstructionCost', ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHERE Module = 'fa' AND DocumentType = 'FixedAssets.ConstructionInProgress' AND Behavior IN ('Construction.AddInvoice', 'Construction.AddStockIssue');
GO
