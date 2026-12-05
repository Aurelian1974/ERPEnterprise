-- Vanzari V2.2 (02.03, V2 3.6–3.11 si 7; V6 3.5): regulile de discount cu tintele, pragurile si rolurile lor, discounturile si exceptiile de pret ale
-- documentelor, setarile de pret ale firmei, starea de aprobare a exceptiilor pe comanda, acordurile de rabat pe rulaj cu estimarea zilnica si decontul.

CREATE TABLE sales.DiscountRule (
    Id                    int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DiscountRule PRIMARY KEY,
    CompanyId             int               NOT NULL CONSTRAINT FK_DiscountRule_Company REFERENCES core.Company (Id),
    Code                  nvarchar(20)      NOT NULL,
    CodeKey               AS (UPPER(Code)) PERSISTED,
    Name                  nvarchar(100)     NOT NULL,
    Kind                  tinyint           NOT NULL,   -- 1 automata, 2 optionala
    [Level]               tinyint           NOT NULL,   -- 1 linie, 2 document
    Calc                  tinyint           NOT NULL,   -- 1 procent, 2 suma pe unitate, 3 suma pe document, 4 bonus in marfa
    [Value]               decimal(19,6)     NULL,       -- gol cand regula are praguri
    IsEditable            bit               NOT NULL CONSTRAINT DF_DiscountRule_IsEditable DEFAULT (0),
    MaxValue              decimal(19,6)     NULL,
    TierBasis             tinyint           NULL,       -- 1 cantitate linie, 2 cantitate document, 3 valoare linie, 4 valoare document
    CurrencyCode          char(3)           NULL CONSTRAINT FK_DiscountRule_Currency REFERENCES core.Currency (Code),
    IsPromotion           bit               NOT NULL CONSTRAINT DF_DiscountRule_IsPromotion DEFAULT (0),
    ExclusiveGroup        varchar(20)       NULL,
    Priority              smallint          NOT NULL CONSTRAINT DF_DiscountRule_Priority DEFAULT (100),
    Presentation          tinyint           NULL,       -- gol = setarea firmei
    DocumentTypes         tinyint           NOT NULL,   -- biti: 1 oferta, 2 comanda, 4 proforma, 8 factura fara sursa, 16 factura cu livrare
    PaymentMethodId       int               NULL CONSTRAINT FK_DiscountRule_PaymentMethod REFERENCES core.PaymentMethod (Id),
    MinDocumentAmount     decimal(19,4)     NULL,
    BuyQty                decimal(19,6)     NULL,
    FreeItemVariantId     int               NULL CONSTRAINT FK_DiscountRule_FreeVariant REFERENCES core.ItemVariant (Id),
    FreeQty               decimal(19,6)     NULL,
    MaxFreeQty            decimal(19,6)     NULL,
    FreeGoodsVatTreatment tinyint           NULL,       -- 1 reducere de pret, 2 livrare fara plata
    ValidFrom             date              NOT NULL,
    ValidTo               date              NULL,
    [Status]              tinyint           NOT NULL CONSTRAINT DF_DiscountRule_Status DEFAULT (1),
    Notes                 nvarchar(500)     NULL,
    CreatedAt             datetime2(3)      NOT NULL CONSTRAINT DF_DiscountRule_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy             int               NOT NULL,
    ModifiedAt            datetime2(3)      NULL,
    ModifiedBy            int               NULL,
    RowVersion            rowversion        NOT NULL,
    CONSTRAINT CK_DiscountRule_Kind CHECK (Kind IN (1, 2) AND [Level] IN (1, 2) AND Calc BETWEEN 1 AND 4 AND [Status] BETWEEN 1 AND 4 AND DocumentTypes BETWEEN 1 AND 31),
    CONSTRAINT CK_DiscountRule_DocAmount CHECK (Calc <> 3 OR [Level] = 2),
    CONSTRAINT CK_DiscountRule_Pct CHECK (Calc <> 1 OR [Value] IS NULL OR [Value] BETWEEN 0 AND 100),
    CONSTRAINT CK_DiscountRule_Editable CHECK (IsEditable = 0 OR (Kind = 2 AND MaxValue IS NOT NULL)),
    CONSTRAINT CK_DiscountRule_FreeGoods CHECK (Calc <> 4 OR ([Level] = 1 AND Kind = 1 AND BuyQty > 0 AND FreeQty > 0 AND FreeGoodsVatTreatment IN (1, 2))),
    CONSTRAINT CK_DiscountRule_Currency CHECK (Calc NOT IN (2, 3) OR CurrencyCode IS NOT NULL),
    CONSTRAINT CK_DiscountRule_Dates CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom),
    CONSTRAINT CK_DiscountRule_Lists CHECK ((TierBasis IS NULL OR TierBasis BETWEEN 1 AND 4) AND (Presentation IS NULL OR Presentation BETWEEN 1 AND 3))
);
CREATE UNIQUE INDEX UX_DiscountRule_Code ON sales.DiscountRule (CompanyId, CodeKey);
CREATE INDEX IX_DiscountRule_Active ON sales.DiscountRule (CompanyId, [Status], ValidFrom, ValidTo) INCLUDE (Kind, [Level], Priority);
GO

-- Conditiile (V2 3.6): pe client 1 client · 2 grupa comerciala · 3 canal · 4 zona · 5 agent · 6 punct de livrare · 7 lista de preturi · 8 tranzactie;
-- pe articol 9 varianta · 10 model · 13 grupa de articole (cu subgrupele). 11 familie si 12 grupa de valori vin cu Nucleul.
CREATE TABLE sales.DiscountRuleTarget (
    Id             int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DiscountRuleTarget PRIMARY KEY,
    DiscountRuleId int     NOT NULL CONSTRAINT FK_DiscountRuleTarget_Rule REFERENCES sales.DiscountRule (Id) ON DELETE CASCADE,
    TargetKind     tinyint NOT NULL,
    TargetId       int     NOT NULL,
    IsExcluded     bit     NOT NULL CONSTRAINT DF_DiscountRuleTarget_Excluded DEFAULT (0),
    CONSTRAINT UQ_DiscountRuleTarget UNIQUE (DiscountRuleId, TargetKind, TargetId),
    CONSTRAINT CK_DiscountRuleTarget_Kind CHECK (TargetKind IN (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 13))
);
CREATE INDEX IX_DiscountRuleTarget_Target ON sales.DiscountRuleTarget (TargetKind, TargetId) INCLUDE (DiscountRuleId, IsExcluded);

CREATE TABLE sales.DiscountRuleTier (
    Id             int IDENTITY(1,1) NOT NULL CONSTRAINT PK_DiscountRuleTier PRIMARY KEY,
    DiscountRuleId int           NOT NULL CONSTRAINT FK_DiscountRuleTier_Rule REFERENCES sales.DiscountRule (Id) ON DELETE CASCADE,
    Threshold      decimal(19,6) NOT NULL,
    [Value]        decimal(19,6) NOT NULL,
    CONSTRAINT UQ_DiscountRuleTier UNIQUE (DiscountRuleId, Threshold),
    CONSTRAINT CK_DiscountRuleTier CHECK (Threshold >= 0 AND [Value] >= 0)
);

CREATE TABLE sales.DiscountRuleRole (
    DiscountRuleId int NOT NULL CONSTRAINT FK_DiscountRuleRole_Rule REFERENCES sales.DiscountRule (Id) ON DELETE CASCADE,
    RoleId         int NOT NULL CONSTRAINT FK_DiscountRuleRole_Role REFERENCES core.Role (Id),
    CONSTRAINT PK_DiscountRuleRole PRIMARY KEY (DiscountRuleId, RoleId)
);
GO

-- Discounturile aplicate pe documente (V2 3.7), in ordinea aplicarii; LineId gol = randul de antet al unui discount pe document.
CREATE TABLE sales.DocumentLineDiscount (
    Id             bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DocumentLineDiscount PRIMARY KEY,
    CompanyId      int           NOT NULL CONSTRAINT FK_DocumentLineDiscount_Company REFERENCES core.Company (Id),
    DocumentType   tinyint       NOT NULL,
    DocumentId     bigint        NOT NULL,
    LineId         bigint        NULL,
    DiscountRuleId int           NULL CONSTRAINT FK_DocumentLineDiscount_Rule REFERENCES sales.DiscountRule (Id),
    Code           nvarchar(20)  NOT NULL,
    IsManual       bit           NOT NULL,
    [Level]        tinyint       NOT NULL,
    Calc           tinyint       NOT NULL,
    [Sequence]     smallint      NOT NULL,
    Pct            decimal(9,4)  NOT NULL,
    AmountPerUnit  decimal(19,6) NOT NULL,
    Amount         decimal(19,2) NOT NULL,
    IsPromotion    bit           NOT NULL,
    BonusQtyBase   decimal(19,6) NULL,
    BonusVariantId int           NULL,
    CONSTRAINT CK_DocumentLineDiscount_Pct CHECK (Pct BETWEEN 0 AND 100)
);
CREATE INDEX IX_DocumentLineDiscount_Document ON sales.DocumentLineDiscount (DocumentType, DocumentId, LineId);
CREATE INDEX IX_DocumentLineDiscount_Rule ON sales.DocumentLineDiscount (DiscountRuleId, DocumentType) INCLUDE (Amount) WHERE DiscountRuleId IS NOT NULL;

-- Exceptiile de pret ale documentului (V2 3.9), rescrise la fiecare salvare: 1 plafon manual · 2 plafon total · 3 marja sub minim · 4 sub cost · 5 pret lipsa.
-- RequiredLevel 255 = blocata (52113, 52114).
CREATE TABLE sales.DocumentPriceException (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DocumentPriceException PRIMARY KEY,
    CompanyId     int           NOT NULL CONSTRAINT FK_DocumentPriceException_Company REFERENCES core.Company (Id),
    DocumentType  tinyint       NOT NULL,
    DocumentId    bigint        NOT NULL,
    LineId        bigint        NULL,
    Kind          tinyint       NOT NULL,
    [Value]       decimal(19,6) NOT NULL,
    Limit         decimal(19,6) NOT NULL,
    RequiredLevel tinyint       NOT NULL,
    CONSTRAINT CK_DocumentPriceException_Kind CHECK (Kind BETWEEN 1 AND 5)
);
CREATE INDEX IX_DocumentPriceException_Document ON sales.DocumentPriceException (DocumentType, DocumentId);
GO

-- Setarile de pret ale firmei (V2 3.10). PriceRulesSeeded: regulile de aprobare de tip 1 se creeaza o singura data.
ALTER TABLE sales.SalesSettings ADD
    LineDiscountCombination     tinyint      NOT NULL CONSTRAINT DF_SalesSettings_LineCombination DEFAULT (1),
    PromotionsExclusive         bit          NOT NULL CONSTRAINT DF_SalesSettings_PromoExclusive DEFAULT (1),
    DefaultDiscountPresentation tinyint      NOT NULL CONSTRAINT DF_SalesSettings_DiscountPresentation DEFAULT (2),
    MaxTotalDiscountPct         decimal(9,4) NOT NULL CONSTRAINT DF_SalesSettings_MaxTotalDiscount DEFAULT (30),
    MinMarginPct                decimal(9,4) NOT NULL CONSTRAINT DF_SalesSettings_MinMargin DEFAULT (8),
    BelowMarginAction           tinyint      NOT NULL CONSTRAINT DF_SalesSettings_BelowMargin DEFAULT (2),
    BelowCostAction             tinyint      NOT NULL CONSTRAINT DF_SalesSettings_BelowCost DEFAULT (2),
    RequireOverrideReason       bit          NOT NULL CONSTRAINT DF_SalesSettings_OverrideReason DEFAULT (0),
    RebateAccrualEnabled        bit          NOT NULL CONSTRAINT DF_SalesSettings_RebateAccrual DEFAULT (1),
    PriceRulesSeeded            bit          NOT NULL CONSTRAINT DF_SalesSettings_PriceRulesSeeded DEFAULT (0),
    CONSTRAINT CK_SalesSettings_V22 CHECK (LineDiscountCombination IN (1, 2) AND DefaultDiscountPresentation IN (1, 2, 3) AND MaxTotalDiscountPct BETWEEN 0 AND 100
        AND MinMarginPct BETWEEN -100 AND 100 AND BelowMarginAction IN (1, 2, 3) AND BelowCostAction IN (2, 3));
GO

-- Comanda: exceptiile curente (Px*), cele aprobate (Approved*), nivelul de aprobare cerut de pret, blocarea si motivul exceptiei (tip 6).
ALTER TABLE sales.SalesOrder ADD
    PriceApprovalLevel tinyint       NULL,
    PriceBlockKind     tinyint       NULL,
    PxManualPct        decimal(9,4)  NULL,
    PxTotalPct         decimal(9,4)  NULL,
    PxMinMarginPct     decimal(9,4)  NULL,
    PxBelowCost        bit           NOT NULL CONSTRAINT DF_SalesOrder_PxBelowCost DEFAULT (0),
    ApprovedManualPct  decimal(9,4)  NULL,
    ApprovedTotalPct   decimal(9,4)  NULL,
    ApprovedMarginPct  decimal(9,4)  NULL,
    ApprovedBelowCost  bit           NOT NULL CONSTRAINT DF_SalesOrder_ApprovedBelowCost DEFAULT (0),
    PriceReasonId      int           NULL CONSTRAINT FK_SalesOrder_PriceReason REFERENCES sales.ReasonCode (Id),
    PriceNote          nvarchar(500) NULL;
ALTER TABLE sales.SalesOrderLine ADD
    RuleDiscountPct decimal(9,4)  NOT NULL CONSTRAINT DF_SalesOrderLine_RuleDiscount DEFAULT (0),
    UnitCostRon     decimal(19,6) NULL,
    MarginPct       decimal(9,4)  NULL;
GO

CREATE TYPE sales.DiscountTargetList AS TABLE (TargetKind tinyint NOT NULL, TargetId int NOT NULL, IsExcluded bit NOT NULL, PRIMARY KEY (TargetKind, TargetId));
CREATE TYPE sales.DiscountTierList AS TABLE (Threshold decimal(19,6) NOT NULL PRIMARY KEY, [Value] decimal(19,6) NOT NULL);
CREATE TYPE sales.DiscountLineList AS TABLE (LineKey int NOT NULL PRIMARY KEY, ItemVariantId int NOT NULL);
CREATE TYPE sales.AppliedDiscountList AS TABLE (
    [LineNo]       smallint      NULL,
    DiscountRuleId int           NULL,
    Code           nvarchar(20)  NOT NULL,
    IsManual       bit           NOT NULL,
    [Level]        tinyint       NOT NULL,
    Calc           tinyint       NOT NULL,
    [Sequence]     smallint      NOT NULL,
    Pct            decimal(9,4)  NOT NULL,
    AmountPerUnit  decimal(19,6) NOT NULL,
    Amount         decimal(19,2) NOT NULL,
    IsPromotion    bit           NOT NULL,
    BonusQtyBase   decimal(19,6) NULL,
    BonusVariantId int           NULL
);
CREATE TYPE sales.PriceExceptionList AS TABLE ([LineNo] smallint NULL, Kind tinyint NOT NULL, [Value] decimal(19,6) NOT NULL, Limit decimal(19,6) NOT NULL,
    RequiredLevel tinyint NOT NULL);
CREATE TYPE sales.PricedLineList AS TABLE ([LineNo] smallint NOT NULL PRIMARY KEY, RuleDiscountPct decimal(9,4) NOT NULL, UnitCostRon decimal(19,6) NULL,
    MarginPct decimal(9,4) NULL);
CREATE TYPE sales.RebateVatList AS TABLE (VatRateId int NOT NULL, VatPercent decimal(9,4) NOT NULL, VatCategoryCode varchar(2) NOT NULL,
    VatExemptionReasonId int NULL, BaseAmount decimal(19,2) NOT NULL, RebateAmount decimal(19,2) NOT NULL);
GO

-- Acordurile de rabat pe rulaj (V2 3.11).
CREATE TABLE sales.RebateAgreement (
    Id            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_RebateAgreement PRIMARY KEY,
    CompanyId     int           NOT NULL CONSTRAINT FK_RebateAgreement_Company REFERENCES core.Company (Id),
    Code          nvarchar(20)  NOT NULL,
    CodeKey       AS (UPPER(Code)) PERSISTED,
    Name          nvarchar(100) NOT NULL,
    PartnerId     int           NOT NULL CONSTRAINT FK_RebateAgreement_Partner REFERENCES core.Partner (Id),
    PeriodKind    tinyint       NOT NULL,   -- 1 luna, 2 trimestru, 3 an
    Basis         tinyint       NOT NULL,   -- 1 valoare neta facturata, 2 cantitate in UM de baza
    IsRetroactive bit           NOT NULL CONSTRAINT DF_RebateAgreement_Retro DEFAULT (1),
    ValidFrom     date          NOT NULL,
    ValidTo       date          NOT NULL,
    [Status]      tinyint       NOT NULL CONSTRAINT DF_RebateAgreement_Status DEFAULT (1),
    Notes         nvarchar(500) NULL,
    CreatedAt     datetime2(3)  NOT NULL CONSTRAINT DF_RebateAgreement_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy     int           NOT NULL,
    ModifiedAt    datetime2(3)  NULL,
    ModifiedBy    int           NULL,
    RowVersion    rowversion    NOT NULL,
    CONSTRAINT CK_RebateAgreement CHECK (PeriodKind IN (1, 2, 3) AND Basis IN (1, 2) AND [Status] IN (1, 2, 3) AND ValidTo >= ValidFrom)
);
CREATE UNIQUE INDEX UX_RebateAgreement_Code ON sales.RebateAgreement (CompanyId, CodeKey);
CREATE INDEX IX_RebateAgreement_Status ON sales.RebateAgreement (CompanyId, [Status]) INCLUDE (PartnerId, ValidFrom, ValidTo);

CREATE TABLE sales.RebateAgreementTarget (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_RebateAgreementTarget PRIMARY KEY,
    AgreementId int     NOT NULL CONSTRAINT FK_RebateAgreementTarget_Agreement REFERENCES sales.RebateAgreement (Id) ON DELETE CASCADE,
    TargetKind  tinyint NOT NULL,
    TargetId    int     NOT NULL,
    IsExcluded  bit     NOT NULL CONSTRAINT DF_RebateAgreementTarget_Excluded DEFAULT (0),
    CONSTRAINT UQ_RebateAgreementTarget UNIQUE (AgreementId, TargetKind, TargetId),
    CONSTRAINT CK_RebateAgreementTarget_Kind CHECK (TargetKind IN (9, 10, 13))
);

CREATE TABLE sales.RebateTier (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_RebateTier PRIMARY KEY,
    AgreementId int           NOT NULL CONSTRAINT FK_RebateTier_Agreement REFERENCES sales.RebateAgreement (Id) ON DELETE CASCADE,
    Threshold   decimal(19,6) NOT NULL,
    Pct         decimal(9,4)  NOT NULL,
    CONSTRAINT UQ_RebateTier UNIQUE (AgreementId, Threshold),
    CONSTRAINT CK_RebateTier CHECK (Threshold >= 0 AND Pct BETWEEN 0 AND 100)
);

-- Estimarea zilnica (jobul AccrueRebates): un rand pe acord, perioada si zi; nu se conteaza.
CREATE TABLE sales.RebateAccrual (
    Id           bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_RebateAccrual PRIMARY KEY,
    AgreementId  int           NOT NULL CONSTRAINT FK_RebateAccrual_Agreement REFERENCES sales.RebateAgreement (Id),
    PeriodStart  date          NOT NULL,
    PeriodEnd    date          NOT NULL,
    AccrualDate  date          NOT NULL,
    Turnover     decimal(19,6) NOT NULL,
    TierPct      decimal(9,4)  NOT NULL,
    RebateAmount decimal(19,2) NOT NULL,
    NextThreshold decimal(19,6) NULL,
    CreatedAt    datetime2(3)  NOT NULL CONSTRAINT DF_RebateAccrual_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT UQ_RebateAccrual UNIQUE (AgreementId, PeriodStart, AccrualDate)
);

-- Decontul de rabat al unei perioade incheiate (V6 3.5): 1 calculat · 2 aprobat · 3 nota emisa.
CREATE TABLE sales.RebateSettlement (
    Id             bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_RebateSettlement PRIMARY KEY,
    CompanyId      int           NOT NULL CONSTRAINT FK_RebateSettlement_Company REFERENCES core.Company (Id),
    AgreementId    int           NOT NULL CONSTRAINT FK_RebateSettlement_Agreement REFERENCES sales.RebateAgreement (Id),
    PeriodFrom     date          NOT NULL,
    PeriodTo       date          NOT NULL,
    TurnoverNet    decimal(19,6) NOT NULL,
    TierPct        decimal(9,4)  NOT NULL,
    RebateAmount   decimal(19,2) NOT NULL,
    AlreadyGranted decimal(19,2) NOT NULL CONSTRAINT DF_RebateSettlement_Granted DEFAULT (0),
    ToGrant        decimal(19,2) NOT NULL,
    [Status]       tinyint       NOT NULL CONSTRAINT DF_RebateSettlement_Status DEFAULT (1),
    ApprovedAt     datetime2(3)  NULL,
    ApprovedBy     int           NULL,
    CreditNoteId   bigint        NULL CONSTRAINT FK_RebateSettlement_CreditNote REFERENCES sales.SalesInvoice (Id),
    CreatedAt      datetime2(3)  NOT NULL CONSTRAINT DF_RebateSettlement_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy      int           NOT NULL,
    RowVersion     rowversion    NOT NULL,
    CONSTRAINT UQ_RebateSettlement UNIQUE (AgreementId, PeriodFrom),
    CONSTRAINT CK_RebateSettlement CHECK ([Status] IN (1, 2, 3) AND PeriodTo >= PeriodFrom AND ToGrant >= 0)
);
CREATE INDEX IX_RebateSettlement_Status ON sales.RebateSettlement (CompanyId, [Status]);

-- Defalcarea decontului pe cotele de TVA ale facturilor din perioada.
CREATE TABLE sales.RebateSettlementVat (
    Id           bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_RebateSettlementVat PRIMARY KEY,
    SettlementId bigint        NOT NULL CONSTRAINT FK_RebateSettlementVat_Settlement REFERENCES sales.RebateSettlement (Id) ON DELETE CASCADE,
    VatRateId    int           NOT NULL CONSTRAINT FK_RebateSettlementVat_Rate REFERENCES core.VatRate (Id),
    VatPercent   decimal(9,4)  NOT NULL,
    VatCategoryCode varchar(2) NOT NULL,
    VatExemptionReasonId int   NULL,
    BaseAmount   decimal(19,2) NOT NULL,
    RebateAmount decimal(19,2) NOT NULL
);
CREATE INDEX IX_RebateSettlementVat_Settlement ON sales.RebateSettlementVat (SettlementId);

ALTER TABLE sales.SalesInvoice ADD CONSTRAINT FK_SI_RebateSettlement FOREIGN KEY (RebateSettlementId) REFERENCES sales.RebateSettlement (Id);
GO
