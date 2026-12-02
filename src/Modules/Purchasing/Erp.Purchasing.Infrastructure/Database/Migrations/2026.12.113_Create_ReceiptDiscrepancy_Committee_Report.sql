-- Achizitii A4.2 (02.04, A4 3.4, 3.6, 4.3-4.5): recepția oarbă (numărare ascunsă, o renumărare), diferențele cu decizie, comisia de recepție pe gestiune și procesul-verbal
-- de constatare (PVR). Utilizatorii (UserId) nu au cheie străină, ca restul coloanelor de utilizator din modul (CreatedBy); existența lor o garantează sesiunea.

-- Recepția oarbă: IsBlind se fixează la generare (tranzacția, apoi firma); CountingClosedAt = „Termină numărarea”; RecountUsed = renumărarea unică a liniilor cu diferențe
-- (A4 4.3 pasul 4); PreviousCountedQty = prima numărare, păstrată în istoric când linia se renumără.
ALTER TABLE purch.GoodsReceipt ADD
    IsBlind           bit          NOT NULL CONSTRAINT DF_GoodsReceipt_IsBlind DEFAULT (0),
    CountingClosedAt  datetime2(3) NULL,
    RecountUsed       bit          NOT NULL CONSTRAINT DF_GoodsReceipt_RecountUsed DEFAULT (0);
GO
ALTER TABLE purch.GoodsReceiptLine ADD PreviousCountedQty decimal(19,6) NULL;
GO

-- Diferențele (A4 3.4). Kind: 1 lipsă, 2 plus, 3 deteriorat, 4 articol greșit, 5 termen prea scurt. Decision: 1 acceptat, 2 refuzat, 3 reclamat (doar la lipsă).
-- IsAuto = calculat din numărare și termene (lipsă, plus, termen scurt) sau derivat din cantitatea refuzată (deteriorat); celelalte sunt introduse de gestionar.
-- ReasonId trimite la nomenclatorul Nucleului „Diferență recepție” (fără cheie străină: nomenclatorul e al Nucleului și se completează de client).
CREATE TABLE purch.GoodsReceiptDiscrepancy (
    Id         bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_GoodsReceiptDiscrepancy PRIMARY KEY,
    LineId     bigint        NOT NULL CONSTRAINT FK_GoodsReceiptDiscrepancy_Line REFERENCES purch.GoodsReceiptLine (Id) ON DELETE CASCADE,
    Kind       tinyint       NOT NULL,
    Qty        decimal(19,6) NOT NULL,
    Decision   tinyint       NOT NULL,
    ReasonId   int           NULL,
    Notes      nvarchar(500) NULL,
    IsAuto     bit           NOT NULL CONSTRAINT DF_GoodsReceiptDiscrepancy_IsAuto DEFAULT (0),
    CreatedAt  datetime2(3)  NOT NULL CONSTRAINT DF_GoodsReceiptDiscrepancy_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy  int           NOT NULL,
    RowVersion rowversion    NOT NULL,
    CONSTRAINT CK_GoodsReceiptDiscrepancy_Kind CHECK (Kind BETWEEN 1 AND 5),
    CONSTRAINT CK_GoodsReceiptDiscrepancy_Decision CHECK (Decision BETWEEN 1 AND 3 AND (Decision <> 3 OR Kind = 1)),
    CONSTRAINT CK_GoodsReceiptDiscrepancy_Qty CHECK (Qty > 0)
);
GO
CREATE INDEX IX_GoodsReceiptDiscrepancy_Line ON purch.GoodsReceiptDiscrepancy (LineId, Kind);
GO

-- Comisia de recepție a gestiunii (A4 3.4). Role: 1 președinte, 2 membru.
CREATE TABLE purch.ReceiptCommitteeMember (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReceiptCommitteeMember PRIMARY KEY,
    CompanyId   int          NOT NULL CONSTRAINT FK_ReceiptCommitteeMember_Company REFERENCES core.Company (Id),
    WarehouseId int          NOT NULL,
    UserId      int          NOT NULL,
    [Role]      tinyint      NOT NULL,
    IsActive    bit          NOT NULL CONSTRAINT DF_ReceiptCommitteeMember_IsActive DEFAULT (1),
    CreatedAt   datetime2(3) NOT NULL CONSTRAINT DF_ReceiptCommitteeMember_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy   int          NOT NULL,
    RowVersion  rowversion   NOT NULL,
    CONSTRAINT UQ_ReceiptCommitteeMember UNIQUE (CompanyId, WarehouseId, UserId),
    CONSTRAINT CK_ReceiptCommitteeMember_Role CHECK ([Role] IN (1, 2))
);
GO

-- Procesul-verbal de constatare (A4 3.4): unul pe NIR; numărul din seria PVR se alocă la validarea NIR-ului. Constatările sunt diferențele NIR-ului, citite din
-- ele (nu copiate), ca PV-ul să nu poată diverge de NIR. SentToSupplierAt = trimiterea către furnizor.
CREATE TABLE purch.ReceiptReport (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReceiptReport PRIMARY KEY,
    CompanyId        int            NOT NULL CONSTRAINT FK_ReceiptReport_Company REFERENCES core.Company (Id),
    ReceiptId        bigint         NOT NULL CONSTRAINT FK_ReceiptReport_Receipt REFERENCES purch.GoodsReceipt (Id),
    Number           nvarchar(30)   NULL,
    ReportDate       date           NOT NULL,
    Conclusion       nvarchar(2000) NULL,
    SentToSupplierAt datetime2(3)   NULL,
    CreatedAt        datetime2(3)   NOT NULL CONSTRAINT DF_ReceiptReport_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy        int            NOT NULL,
    ModifiedAt       datetime2(3)   NULL,
    ModifiedBy       int            NULL,
    RowVersion       rowversion     NOT NULL,
    CONSTRAINT UQ_ReceiptReport_Receipt UNIQUE (ReceiptId)
);
CREATE UNIQUE INDEX UX_ReceiptReport_Number ON purch.ReceiptReport (CompanyId, Number) WHERE Number IS NOT NULL;
GO

-- Membrii PV-ului: un utilizator (președinte sau membru) sau o persoană externă (delegatul transportatorului sau al furnizorului). Role: 1 președinte, 2 membru, 3 extern.
CREATE TABLE purch.ReceiptReportMember (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReceiptReportMember PRIMARY KEY,
    ReportId         bigint        NOT NULL CONSTRAINT FK_ReceiptReportMember_Report REFERENCES purch.ReceiptReport (Id) ON DELETE CASCADE,
    UserId           int           NULL,
    ExternalName     nvarchar(150) NULL,
    ExternalDocument nvarchar(100) NULL,
    ExternalCapacity nvarchar(100) NULL,
    [Role]           tinyint       NOT NULL,
    Signed           bit           NOT NULL CONSTRAINT DF_ReceiptReportMember_Signed DEFAULT (0),
    CONSTRAINT CK_ReceiptReportMember_Role CHECK ([Role] IN (1, 2, 3)),
    CONSTRAINT CK_ReceiptReportMember_Who CHECK (([Role] = 3 AND UserId IS NULL AND ExternalName IS NOT NULL) OR ([Role] IN (1, 2) AND UserId IS NOT NULL))
);
GO
CREATE UNIQUE INDEX UX_ReceiptReportMember_User ON purch.ReceiptReportMember (ReportId, UserId) WHERE UserId IS NOT NULL;
GO

-- Setările A4.2 (A4 3.6), pe firmă: renumărarea, comisia și termenul rămas la recepție.
ALTER TABLE purch.PurchaseSettings ADD
    BlindRecountAllowed     bit           NOT NULL CONSTRAINT DF_PurchaseSettings_BlindRecountAllowed DEFAULT (1),
    ReceiptCommitteeMode    tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_ReceiptCommitteeMode DEFAULT (1),
    ReceiptCommitteeAboveRon decimal(19,4) NULL,
    ReceiptMinShelfLifePct  decimal(9,4)  NOT NULL CONSTRAINT DF_PurchaseSettings_ReceiptMinShelfLifePct DEFAULT (0);
GO
ALTER TABLE purch.PurchaseSettings ADD
    CONSTRAINT CK_PurchaseSettings_ReceiptCommitteeMode CHECK (ReceiptCommitteeMode IN (0, 1, 2)),
    CONSTRAINT CK_PurchaseSettings_ReceiptMinShelfLifePct CHECK (ReceiptMinShelfLifePct BETWEEN 0 AND 100),
    CONSTRAINT CK_PurchaseSettings_ReceiptCommitteeAboveRon CHECK (ReceiptCommitteeAboveRon IS NULL OR ReceiptCommitteeAboveRon >= 0);
GO
