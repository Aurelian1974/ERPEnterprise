-- Achizitii A2.1 (02.04, A2 3.1, 3.2, 3.6): referatul de necesitate (seria RF) cu liniile codificate sau necodificate, pretul estimat si sursa lui, aprobarea pe
-- niveluri (regulile si jurnalul existente din A3, DocumentType = 'PurchaseRequest') si setarile A2. Numarul se aloca la trimitere.

ALTER TABLE purch.PurchaseSettings ADD
    NeedReviewDays           smallint      NOT NULL CONSTRAINT DF_PurchaseSettings_NeedReviewDays DEFAULT (7),
    RfqRequiredAboveRon      decimal(19,4) NOT NULL CONSTRAINT DF_PurchaseSettings_RfqRequiredAbove DEFAULT (20000),
    MinQuotesAboveRon        decimal(19,4) NOT NULL CONSTRAINT DF_PurchaseSettings_MinQuotesAbove DEFAULT (20000),
    MinQuotesCount           tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_MinQuotesCount DEFAULT (3),
    RfqResponseDays          tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_RfqResponseDays DEFAULT (5),
    QuoteComparisonBasis     tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_QuoteBasis DEFAULT (1),
    QuoteWeightPrice         tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_WeightPrice DEFAULT (70),
    QuoteWeightLeadTime      tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_WeightLead DEFAULT (15),
    QuoteWeightPaymentTerm   tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_WeightPayment DEFAULT (10),
    QuoteWeightRating        tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_WeightRating DEFAULT (5),
    ApprovalReminderHours    smallint      NOT NULL CONSTRAINT DF_PurchaseSettings_ApprovalReminder DEFAULT (24),
    RequestApprovalRulesSeeded bit         NOT NULL CONSTRAINT DF_PurchaseSettings_RequestRulesSeeded DEFAULT (0),
    CONSTRAINT CK_PurchaseSettings_QuoteBasis CHECK (QuoteComparisonBasis IN (1, 2)),
    CONSTRAINT CK_PurchaseSettings_QuoteWeights CHECK (QuoteWeightPrice + QuoteWeightLeadTime + QuoteWeightPaymentTerm + QuoteWeightRating = 100);
GO

-- Firmele activate inainte primesc regulile livrate la urmatoarea initializare doar daca nu au deja reguli de referate.
GO

-- Status: 1 Ciorna, 2 De aprobat, 3 Aprobat, 4 Inchis, 7 Respins, 9 Anulat. Priority: 1 Normala, 2 Urgenta.
CREATE TABLE purch.PurchaseRequest (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseRequest PRIMARY KEY,
    CompanyId          int               NOT NULL CONSTRAINT FK_PurchaseRequest_Company REFERENCES core.Company (Id),
    Number             nvarchar(30)      NULL,
    DocDate            date              NOT NULL,
    TransactionTypeId  int               NOT NULL CONSTRAINT FK_PurchaseRequest_Transaction REFERENCES core.TransactionType (Id),
    RequesterUserId    int               NOT NULL CONSTRAINT FK_PurchaseRequest_Requester REFERENCES core.[User] (Id),
    CostCenterId       int               NULL CONSTRAINT FK_PurchaseRequest_CostCenter REFERENCES core.DimensionValue (Id),
    ProjectId          int               NULL CONSTRAINT FK_PurchaseRequest_Project REFERENCES core.DimensionValue (Id),
    WarehouseId        int               NULL,
    NeededBy           date              NOT NULL,
    [Priority]         tinyint           NOT NULL CONSTRAINT DF_PurchaseRequest_Priority DEFAULT (1),
    Justification      nvarchar(1000)    NULL,
    [Status]           tinyint           NOT NULL CONSTRAINT DF_PurchaseRequest_Status DEFAULT (1),
    EstimatedValueRon  decimal(19,4)     NOT NULL CONSTRAINT DF_PurchaseRequest_Value DEFAULT (0),
    RequiredLevel      tinyint           NOT NULL CONSTRAINT DF_PurchaseRequest_Required DEFAULT (0),
    CurrentLevel       tinyint           NOT NULL CONSTRAINT DF_PurchaseRequest_Current DEFAULT (0),
    SubmittedAt        datetime2(3)      NULL,
    SubmittedBy        int               NULL,
    ApprovedAt         datetime2(3)      NULL,
    ClosedAt           datetime2(3)      NULL,
    CancelReason       nvarchar(500)     NULL,
    CreatedAt          datetime2(3)      NOT NULL CONSTRAINT DF_PurchaseRequest_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy          int               NOT NULL,
    ModifiedAt         datetime2(3)      NULL,
    ModifiedBy         int               NULL,
    RowVersion         rowversion        NOT NULL,
    CONSTRAINT CK_PurchaseRequest_Status CHECK ([Status] IN (1, 2, 3, 4, 7, 9)),
    CONSTRAINT CK_PurchaseRequest_Priority CHECK ([Priority] IN (1, 2)),
    CONSTRAINT CK_PurchaseRequest_Numbered CHECK ([Status] = 1 OR Number IS NOT NULL OR [Status] = 9)
);
CREATE UNIQUE INDEX UX_PurchaseRequest_Number ON purch.PurchaseRequest (CompanyId, Number) WHERE Number IS NOT NULL;
CREATE INDEX IX_PurchaseRequest_Status ON purch.PurchaseRequest (CompanyId, [Status], CurrentLevel);
CREATE INDEX IX_PurchaseRequest_Requester ON purch.PurchaseRequest (RequesterUserId, [Status]);
GO

-- ItemKind (linia necodificata): 1 stocabil, 2 nestocabil / obiect de inventar, 3 serviciu, 4 imobilizare. EstimatedPriceSource: 1 lista furnizorului preferat,
-- 2 ultimul pret de achizitie, 3 costul mediu din stoc, 4 scris de solicitant. LineStatus: 1 activa, 2 respinsa la aprobare.
CREATE TABLE purch.PurchaseRequestLine (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PurchaseRequestLine PRIMARY KEY,
    RequestId             bigint            NOT NULL CONSTRAINT FK_PurchaseRequestLine_Request REFERENCES purch.PurchaseRequest (Id),
    LineNumber                smallint          NOT NULL,
    ItemVariantId         int               NULL CONSTRAINT FK_PurchaseRequestLine_ItemVariant REFERENCES core.ItemVariant (Id),
    Description           nvarchar(300)     NULL,
    ItemKind              tinyint           NOT NULL,
    UomId                 int               NOT NULL CONSTRAINT FK_PurchaseRequestLine_Uom REFERENCES core.UnitOfMeasure (Id),
    UomFactor             decimal(19,6)     NOT NULL CONSTRAINT DF_PurchaseRequestLine_UomFactor DEFAULT (1),
    Qty                   decimal(19,6)     NOT NULL,
    ApprovedQty           decimal(19,6)     NULL,
    EstimatedUnitPrice    decimal(19,6)     NOT NULL,
    EstimatedPriceSource  tinyint           NOT NULL,
    SuggestedPartnerId    int               NULL CONSTRAINT FK_PurchaseRequestLine_Partner REFERENCES core.Partner (Id),
    NeededBy              date              NOT NULL,
    WarehouseId           int               NULL,
    CostCenterId          int               NULL CONSTRAINT FK_PurchaseRequestLine_CostCenter REFERENCES core.DimensionValue (Id),
    ProjectId             int               NULL CONSTRAINT FK_PurchaseRequestLine_Project REFERENCES core.DimensionValue (Id),
    LineStatus            tinyint           NOT NULL CONSTRAINT DF_PurchaseRequestLine_LineStatus DEFAULT (1),
    RejectReason          nvarchar(300)     NULL,
    Notes                 nvarchar(500)     NULL,
    RowVersion            rowversion        NOT NULL,
    CONSTRAINT UQ_PurchaseRequestLine_LineNo UNIQUE (RequestId, LineNumber),
    CONSTRAINT CK_PurchaseRequestLine_Identity CHECK (ItemVariantId IS NOT NULL OR Description IS NOT NULL),
    CONSTRAINT CK_PurchaseRequestLine_Kind CHECK (ItemKind BETWEEN 1 AND 4),
    CONSTRAINT CK_PurchaseRequestLine_Qty CHECK (Qty > 0 AND (ApprovedQty IS NULL OR (ApprovedQty >= 0 AND ApprovedQty <= Qty))),
    CONSTRAINT CK_PurchaseRequestLine_Price CHECK (EstimatedUnitPrice >= 0 AND EstimatedPriceSource BETWEEN 1 AND 4),
    CONSTRAINT CK_PurchaseRequestLine_Reject CHECK (LineStatus = 1 OR (LineStatus = 2 AND RejectReason IS NOT NULL))
);
CREATE INDEX IX_PurchaseRequestLine_Variant ON purch.PurchaseRequestLine (ItemVariantId) WHERE LineStatus = 1;
GO
