-- Achizitii A5.2 (02.04, A5 3.3, 4.4–4.6, 7): potrivirea comanda–NIR–factura pe linii, repartizarea liniilor pe centre de cost si proiecte, sabloanele de repartizare
-- si nivelurile de aprobare ale facturii. LandedCostId trimite la documentul CA al Stocurilor (inv.LandedCost), fara cheie straina intre schemele modulelor.

CREATE TABLE purch.SupplierInvoiceMatch (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierInvoiceMatch PRIMARY KEY,
    LineId              bigint            NOT NULL CONSTRAINT FK_SupplierInvoiceMatch_Line REFERENCES purch.SupplierInvoiceLine (Id),
    OrderLineId         bigint            NULL CONSTRAINT FK_SupplierInvoiceMatch_OrderLine REFERENCES purch.PurchaseOrderLine (Id),
    ReceiptLineId       bigint            NULL CONSTRAINT FK_SupplierInvoiceMatch_ReceiptLine REFERENCES purch.GoodsReceiptLine (Id),
    MatchedQty          decimal(19,6)     NOT NULL,
    OrderPrice          decimal(19,6)     NULL,
    ReceiptPrice        decimal(19,6)     NULL,
    InvoicePrice        decimal(19,6)     NOT NULL,
    QtyDiff             decimal(19,6)     NOT NULL CONSTRAINT DF_SupplierInvoiceMatch_QtyDiff DEFAULT (0),
    PriceDiffAmountRon  decimal(19,4)     NOT NULL CONSTRAINT DF_SupplierInvoiceMatch_PriceDiff DEFAULT (0),
    Result              tinyint           NOT NULL CONSTRAINT CK_SupplierInvoiceMatch_Result CHECK (Result BETWEEN 1 AND 6),
    Decision            tinyint           NULL CONSTRAINT CK_SupplierInvoiceMatch_Decision CHECK (Decision BETWEEN 1 AND 3),
    Reason              nvarchar(500)     NULL,
    DecidedBy           int               NULL CONSTRAINT FK_SupplierInvoiceMatch_DecidedBy REFERENCES core.[User] (Id),
    DecidedAt           datetime2(0)      NULL,
    LandedCostId        int               NULL,
    CONSTRAINT CK_SupplierInvoiceMatch_Decided CHECK ((Decision IS NULL AND DecidedBy IS NULL) OR (Decision IS NOT NULL AND DecidedBy IS NOT NULL AND DecidedAt IS NOT NULL))
);
GO
CREATE INDEX IX_SupplierInvoiceMatch_Line ON purch.SupplierInvoiceMatch (LineId);
CREATE INDEX IX_SupplierInvoiceMatch_ReceiptLine ON purch.SupplierInvoiceMatch (ReceiptLineId) WHERE ReceiptLineId IS NOT NULL;
GO

-- Repartizarea unei linii (A5 3.3): procent sau suma (exact unul), cu valoarea in lei calculata; Σ = 100% sau valoarea liniei (53408, verificat la salvare).
CREATE TABLE purch.SupplierInvoiceLineSplit (
    Id           bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierInvoiceLineSplit PRIMARY KEY,
    LineId       bigint            NOT NULL CONSTRAINT FK_SupplierInvoiceLineSplit_Line REFERENCES purch.SupplierInvoiceLine (Id),
    CostCenterId int               NULL CONSTRAINT FK_SupplierInvoiceLineSplit_CostCenter REFERENCES core.DimensionValue (Id),
    ProjectId    int               NULL CONSTRAINT FK_SupplierInvoiceLineSplit_Project REFERENCES core.DimensionValue (Id),
    Pct          decimal(9,4)      NULL,
    Amount       decimal(19,4)     NULL,
    AmountRon    decimal(19,4)     NOT NULL,
    CONSTRAINT CK_SupplierInvoiceLineSplit_Kind CHECK ((Pct IS NULL AND Amount IS NOT NULL) OR (Pct IS NOT NULL AND Amount IS NULL)),
    CONSTRAINT CK_SupplierInvoiceLineSplit_Target CHECK (CostCenterId IS NOT NULL OR ProjectId IS NOT NULL)
);
GO
CREATE INDEX IX_SupplierInvoiceLineSplit_Line ON purch.SupplierInvoiceLineSplit (LineId);
GO

-- Sabloanele de repartizare (A5 3.3, 4.6): procentele pe centre de cost si proiecte, propuse automat dupa furnizor si articol.
CREATE TABLE purch.CostSplitTemplate (
    Id         int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CostSplitTemplate PRIMARY KEY,
    CompanyId  int               NOT NULL CONSTRAINT FK_CostSplitTemplate_Company REFERENCES core.Company (Id),
    Code       nvarchar(30)      NOT NULL,
    CodeKey    AS UPPER(Code) PERSISTED,
    Name       nvarchar(200)     NOT NULL,
    PartnerId  int               NULL CONSTRAINT FK_CostSplitTemplate_Partner REFERENCES core.Partner (Id),
    ItemId     int               NULL CONSTRAINT FK_CostSplitTemplate_Item REFERENCES core.Item (Id),
    IsActive   bit               NOT NULL CONSTRAINT DF_CostSplitTemplate_IsActive DEFAULT (1),
    CreatedAt  datetime2(3)      NOT NULL CONSTRAINT DF_CostSplitTemplate_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy  int               NOT NULL,
    ModifiedAt datetime2(3)      NULL,
    ModifiedBy int               NULL,
    RowVersion rowversion        NOT NULL
);
GO
CREATE UNIQUE INDEX UX_CostSplitTemplate_Code ON purch.CostSplitTemplate (CompanyId, CodeKey);
GO
CREATE TABLE purch.CostSplitTemplateLine (
    Id           int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CostSplitTemplateLine PRIMARY KEY,
    TemplateId   int               NOT NULL CONSTRAINT FK_CostSplitTemplateLine_Template REFERENCES purch.CostSplitTemplate (Id),
    CostCenterId int               NULL CONSTRAINT FK_CostSplitTemplateLine_CostCenter REFERENCES core.DimensionValue (Id),
    ProjectId    int               NULL CONSTRAINT FK_CostSplitTemplateLine_Project REFERENCES core.DimensionValue (Id),
    Pct          decimal(9,4)      NOT NULL,
    CONSTRAINT CK_CostSplitTemplateLine_Pct CHECK (Pct > 0 AND Pct <= 100),
    CONSTRAINT CK_CostSplitTemplateLine_Target CHECK (CostCenterId IS NOT NULL OR ProjectId IS NOT NULL)
);
GO

-- Aprobarea facturii (A5 4.5): nivelul cerut si cel curent, cine si cand a trimis-o spre aprobare (autorul nu aproba).
ALTER TABLE purch.SupplierInvoice ADD
    RequiredApprovalLevel tinyint      NULL,
    CurrentApprovalLevel  tinyint      NULL,
    SubmittedAt           datetime2(3) NULL,
    SubmittedBy           int          NULL;
GO
