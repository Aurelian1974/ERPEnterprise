-- Achizitii A6.3 (02.04, A6 3.1–3.4, 4.2–4.6, 7): DVI-ul cu liniile si sursele lui (liniile facturii de import), taxele vamale propuse dupa tara (rate si grupuri
-- de tari), componentele costului pe linia NIR-ului, consumul liniilor de cost (o linie de factura auxiliara sau de DVI intra o singura data in stoc: pe NIR-ul
-- de import sau intr-un CA), documentul de repartizare a costurilor sosite dupa receptie (CA-NIR) si dosarele de import.

CREATE TABLE purch.CustomsCountryGroup (
    Id         int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CustomsCountryGroup PRIMARY KEY,
    Code       nvarchar(20)      NOT NULL,
    CodeKey    AS UPPER(Code) PERSISTED,
    Name       nvarchar(150)     NOT NULL,
    IsActive   bit               NOT NULL CONSTRAINT DF_CustomsCountryGroup_IsActive DEFAULT (1)
);
CREATE UNIQUE INDEX UX_CustomsCountryGroup_Code ON purch.CustomsCountryGroup (CodeKey);
GO

CREATE TABLE purch.CustomsCountryGroupMember (
    GroupId     int     NOT NULL CONSTRAINT FK_CustomsCountryGroupMember_Group REFERENCES purch.CustomsCountryGroup (Id),
    CountryCode char(2) NOT NULL CONSTRAINT FK_CustomsCountryGroupMember_Country REFERENCES core.Country (Code),
    CONSTRAINT PK_CustomsCountryGroupMember PRIMARY KEY (GroupId, CountryCode)
);
CREATE INDEX IX_CustomsCountryGroupMember_Country ON purch.CustomsCountryGroupMember (CountryCode);
GO

-- MeasureType: 1 taxa vamala, 2 antidumping, 3 compensatorie. Tara sau grupul (exact unul) sau niciunul (erga omnes). Source: 1 utilizator, 2 fisier, 3 din DVI.
CREATE TABLE purch.CustomsDutyRate (
    Id                int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CustomsDutyRate PRIMARY KEY,
    CnCode            varchar(10)       NOT NULL CONSTRAINT CK_CustomsDutyRate_Cn CHECK (CnCode NOT LIKE '%[^0-9]%' AND LEN(CnCode) IN (8, 10)),
    CountryCode       char(2)           NULL CONSTRAINT FK_CustomsDutyRate_Country REFERENCES core.Country (Code),
    CountryGroupId    int               NULL CONSTRAINT FK_CustomsDutyRate_Group REFERENCES purch.CustomsCountryGroup (Id),
    PreferenceCode    varchar(3)        NOT NULL CONSTRAINT DF_CustomsDutyRate_Preference DEFAULT ('100'),
    MeasureType       tinyint           NOT NULL CONSTRAINT DF_CustomsDutyRate_Measure DEFAULT (1),
    RatePct           decimal(9,4)      NOT NULL,
    ProofOfOriginType nvarchar(20)      NULL,
    ValidFrom         date              NOT NULL,
    ValidTo           date              NULL,
    Source            tinyint           NOT NULL CONSTRAINT DF_CustomsDutyRate_Source DEFAULT (1),
    CreatedAt         datetime2(3)      NOT NULL CONSTRAINT DF_CustomsDutyRate_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int               NOT NULL,
    CONSTRAINT CK_CustomsDutyRate_Target CHECK (CountryCode IS NULL OR CountryGroupId IS NULL),
    CONSTRAINT CK_CustomsDutyRate_Measure CHECK (MeasureType IN (1, 2, 3)),
    CONSTRAINT CK_CustomsDutyRate_Rate CHECK (RatePct >= 0),
    CONSTRAINT CK_CustomsDutyRate_Validity CHECK (ValidTo IS NULL OR ValidTo >= ValidFrom)
);
CREATE INDEX IX_CustomsDutyRate_Cn ON purch.CustomsDutyRate (CnCode, MeasureType, ValidFrom) INCLUDE (CountryCode, CountryGroupId, PreferenceCode, RatePct);
GO

-- DVI-ul (3.1). VatPaymentMode: 1 platit in vama (4426 = 446), 2 certificat de amanare (4426 = 4427). Status: 1 Ciorna, 3 Validat, 4 Stornat, 9 Anulat.
CREATE TABLE purch.ImportCustomsDeclaration (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ImportCustomsDeclaration PRIMARY KEY,
    CompanyId           int               NOT NULL CONSTRAINT FK_ImportCustomsDeclaration_Company REFERENCES core.Company (Id),
    Number              nvarchar(30)      NULL,
    TransactionTypeId   int               NOT NULL CONSTRAINT FK_ImportCustomsDeclaration_Transaction REFERENCES core.TransactionType (Id),
    PartnerId           int               NOT NULL CONSTRAINT FK_ImportCustomsDeclaration_Partner REFERENCES core.Partner (Id),
    Mrn                 varchar(18)       NOT NULL,
    DeclarationDate     date              NOT NULL,
    CustomsOfficeCode   varchar(10)       NULL,
    BrokerPartnerId     int               NULL CONSTRAINT FK_ImportCustomsDeclaration_Broker REFERENCES core.Partner (Id),
    DispatchCountryCode char(2)           NULL CONSTRAINT FK_ImportCustomsDeclaration_Dispatch REFERENCES core.Country (Code),
    OriginCountryCode   char(2)           NULL CONSTRAINT FK_ImportCustomsDeclaration_Origin REFERENCES core.Country (Code),
    PreferenceCode      varchar(3)        NOT NULL CONSTRAINT DF_ImportCustomsDeclaration_Preference DEFAULT ('100'),
    ProofOfOriginType   nvarchar(20)      NULL,
    ProofOfOriginNo     nvarchar(40)      NULL,
    CustomsCurrencyCode char(3)           NOT NULL CONSTRAINT FK_ImportCustomsDeclaration_Currency REFERENCES core.Currency (Code),
    CustomsExchangeRate decimal(19,8)     NOT NULL,
    CustomsRegime       varchar(4)        NOT NULL CONSTRAINT DF_ImportCustomsDeclaration_Regime DEFAULT ('4000'),
    VatPaymentMode      tinyint           NOT NULL CONSTRAINT DF_ImportCustomsDeclaration_VatMode DEFAULT (1),
    CustomsValueRon     decimal(19,4)     NOT NULL CONSTRAINT DF_ImportCustomsDeclaration_Value DEFAULT (0),
    DutyRon             decimal(19,4)     NOT NULL CONSTRAINT DF_ImportCustomsDeclaration_Duty DEFAULT (0),
    ExciseRon           decimal(19,4)     NOT NULL CONSTRAINT DF_ImportCustomsDeclaration_Excise DEFAULT (0),
    OtherTaxesRon       decimal(19,4)     NOT NULL CONSTRAINT DF_ImportCustomsDeclaration_Other DEFAULT (0),
    VatBaseRon          decimal(19,4)     NOT NULL CONSTRAINT DF_ImportCustomsDeclaration_VatBase DEFAULT (0),
    VatRon              decimal(19,4)     NOT NULL CONSTRAINT DF_ImportCustomsDeclaration_Vat DEFAULT (0),
    [Status]            tinyint           NOT NULL CONSTRAINT DF_ImportCustomsDeclaration_Status DEFAULT (1),
    ReversalOfId        bigint            NULL CONSTRAINT FK_ImportCustomsDeclaration_Reversal REFERENCES purch.ImportCustomsDeclaration (Id),
    Notes               nvarchar(500)     NULL,
    ValidatedAt         datetime2(3)      NULL,
    ValidatedBy         int               NULL,
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_ImportCustomsDeclaration_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy           int               NOT NULL,
    ModifiedAt          datetime2(3)      NULL,
    ModifiedBy          int               NULL,
    RowVersion          rowversion        NOT NULL,
    CONSTRAINT CK_ImportCustomsDeclaration_Status CHECK ([Status] IN (1, 3, 4, 9)),
    CONSTRAINT CK_ImportCustomsDeclaration_VatMode CHECK (VatPaymentMode IN (1, 2)),
    CONSTRAINT CK_ImportCustomsDeclaration_Rate CHECK (CustomsExchangeRate > 0)
);
CREATE UNIQUE INDEX UX_ImportCustomsDeclaration_Mrn ON purch.ImportCustomsDeclaration (CompanyId, Mrn) WHERE [Status] <> 9 AND ReversalOfId IS NULL;
CREATE UNIQUE INDEX UX_ImportCustomsDeclaration_Number ON purch.ImportCustomsDeclaration (CompanyId, Number) WHERE Number IS NOT NULL;
CREATE INDEX IX_ImportCustomsDeclaration_Date ON purch.ImportCustomsDeclaration (CompanyId, DeclarationDate);
GO

CREATE TABLE purch.ImportCustomsDeclarationLine (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ImportCustomsDeclarationLine PRIMARY KEY,
    DeclarationId         bigint            NOT NULL CONSTRAINT FK_ICDLine_Declaration REFERENCES purch.ImportCustomsDeclaration (Id),
    ItemNo                smallint          NOT NULL,
    NcCode                varchar(10)       NOT NULL CONSTRAINT CK_ICDLine_Nc CHECK (NcCode NOT LIKE '%[^0-9]%' AND LEN(NcCode) IN (8, 10)),
    OriginCountryCode     char(2)           NULL CONSTRAINT FK_ICDLine_Country REFERENCES core.Country (Code),
    PreferenceCode        varchar(3)        NOT NULL CONSTRAINT DF_ICDLine_Preference DEFAULT ('100'),
    ProofOfOriginType     nvarchar(20)      NULL,
    ProofOfOriginNo       nvarchar(40)      NULL,
    NetMassKg             decimal(19,6)     NOT NULL CONSTRAINT DF_ICDLine_Mass DEFAULT (0),
    SupplementaryQty      decimal(19,6)     NULL,
    InvoiceValueCurrency  decimal(19,4)     NOT NULL,
    CustomsValueRon       decimal(19,4)     NOT NULL,
    ProposedDutyRatePct   decimal(9,4)      NULL,
    ProposedDutyRon       decimal(19,4)     NULL,
    ProposedAdditionalRon decimal(19,4)     NULL,
    ProposedVatRon        decimal(19,4)     NULL,
    DutyRatePct           decimal(9,4)      NOT NULL CONSTRAINT DF_ICDLine_DutyRate DEFAULT (0),
    DutyRon               decimal(19,4)     NOT NULL CONSTRAINT DF_ICDLine_Duty DEFAULT (0),
    AdditionalDutyRatePct decimal(9,4)      NOT NULL CONSTRAINT DF_ICDLine_AddRate DEFAULT (0),
    AdditionalDutyRon     decimal(19,4)     NOT NULL CONSTRAINT DF_ICDLine_Add DEFAULT (0),
    ExciseRon             decimal(19,4)     NOT NULL CONSTRAINT DF_ICDLine_Excise DEFAULT (0),
    OtherTaxesRon         decimal(19,4)     NOT NULL CONSTRAINT DF_ICDLine_Other DEFAULT (0),
    VatBaseRon            decimal(19,4)     NOT NULL,
    VatRatePct            decimal(9,4)      NOT NULL,
    VatRon                decimal(19,4)     NOT NULL,
    CONSTRAINT UQ_ICDLine UNIQUE (DeclarationId, ItemNo),
    CONSTRAINT CK_ICDLine_Amounts CHECK (CustomsValueRon >= 0 AND DutyRon >= 0 AND AdditionalDutyRon >= 0 AND ExciseRon >= 0 AND VatBaseRon >= 0)
);
CREATE INDEX IX_ICDLine_Nc ON purch.ImportCustomsDeclarationLine (NcCode);
GO

-- Sursele liniei DVI (legaturile CUSTOMS): liniile facturii de import acoperite, cu partea de valoare. O linie de factura e acoperita de cel mult un DVI activ (53653).
CREATE TABLE purch.ImportCustomsDeclarationSource (
    Id             bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ImportCustomsDeclarationSource PRIMARY KEY,
    DeclarationId  bigint            NOT NULL CONSTRAINT FK_ICDSource_Declaration REFERENCES purch.ImportCustomsDeclaration (Id),
    LineId         bigint            NOT NULL CONSTRAINT FK_ICDSource_Line REFERENCES purch.ImportCustomsDeclarationLine (Id),
    InvoiceId      bigint            NOT NULL CONSTRAINT FK_ICDSource_Invoice REFERENCES purch.SupplierInvoice (Id),
    InvoiceLineId  bigint            NOT NULL CONSTRAINT FK_ICDSource_InvoiceLine REFERENCES purch.SupplierInvoiceLine (Id),
    CONSTRAINT UQ_ICDSource UNIQUE (LineId, InvoiceLineId)
);
CREATE INDEX IX_ICDSource_InvoiceLine ON purch.ImportCustomsDeclarationSource (InvoiceLineId) INCLUDE (DeclarationId);
GO

-- Componentele costului pe linia NIR-ului (3.2). Component: 1 marfa, 2 taxa vamala, 3 acciza, 4 transport extern, 5 transport intern, 6 comision vamal,
-- 7 asigurare, 8 manipulare, 9 altele. SourceType: SupplierInvoiceLine, CustomsDeclarationLine, LandedCostLine. LandedCostId = CA-ul care a adus componenta.
CREATE TABLE purch.GoodsReceiptLineCost (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_GoodsReceiptLineCost PRIMARY KEY,
    ReceiptLineId    bigint            NOT NULL CONSTRAINT FK_GoodsReceiptLineCost_Line REFERENCES purch.GoodsReceiptLine (Id),
    Component        tinyint           NOT NULL,
    SourceType       varchar(30)       NOT NULL,
    SourceLineId     bigint            NOT NULL,
    AmountRon        decimal(19,4)     NOT NULL,
    AllocationBasis  tinyint           NULL,
    InvoiceValueRon  decimal(19,4)     NULL,
    LandedCostId     bigint            NULL,
    CONSTRAINT CK_GoodsReceiptLineCost_Component CHECK (Component BETWEEN 1 AND 9)
);
CREATE UNIQUE INDEX UX_GoodsReceiptLineCost_Source ON purch.GoodsReceiptLineCost (SourceType, SourceLineId, ReceiptLineId);
CREATE INDEX IX_GoodsReceiptLineCost_Line ON purch.GoodsReceiptLineCost (ReceiptLineId) INCLUDE (Component, AmountRon);
GO

-- Consumul unei linii de cost (regula 2): linia facturii auxiliare (LineKind 3) sau linia DVI-ului intra o singura data in stoc (53655). ReceiptId = NIR-ul de import
-- care a consumat-o; LandedCostId = CA-ul. Randul se sterge la anularea NIR-ului in ciorna sau a CA-ului.
CREATE TABLE purch.LandedCostConsumption (
    SourceType     varchar(30)  NOT NULL,
    SourceLineId   bigint       NOT NULL,
    ReceiptId      bigint       NULL CONSTRAINT FK_LandedCostConsumption_Receipt REFERENCES purch.GoodsReceipt (Id),
    LandedCostId   bigint       NULL,
    Component      tinyint      NOT NULL,
    AmountRon      decimal(19,4) NOT NULL,
    CreatedAt      datetime2(3) NOT NULL CONSTRAINT DF_LandedCostConsumption_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT PK_LandedCostConsumption PRIMARY KEY (SourceType, SourceLineId),
    CONSTRAINT CK_LandedCostConsumption_Target CHECK ((ReceiptId IS NULL AND LandedCostId IS NOT NULL) OR (ReceiptId IS NOT NULL AND LandedCostId IS NULL))
);
GO

-- Documentul CA-NIR (4.5): costul sosit dupa receptie, repartizat pe liniile NIR-urilor validate. Basis: 1 valoare, 2 cantitate, 3 greutate, 4 volum, 5 manual.
-- Status: 1 Ciorna, 3 Validat, 9 Anulat. StockAdjustmentId = documentul CA din Stocuri (S3).
CREATE TABLE purch.LandedCostAllocation (
    Id                 bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_LandedCostAllocation PRIMARY KEY,
    CompanyId          int               NOT NULL CONSTRAINT FK_LandedCostAllocation_Company REFERENCES core.Company (Id),
    TransactionTypeId  int               NOT NULL CONSTRAINT FK_LandedCostAllocation_Transaction REFERENCES core.TransactionType (Id),
    SourceType         varchar(30)       NOT NULL,
    SourceDocumentId   bigint            NOT NULL,
    AllocationDate     date              NOT NULL,
    Basis              tinyint           NOT NULL,
    Component          tinyint           NOT NULL,
    AmountRon          decimal(19,4)     NOT NULL,
    [Status]           tinyint           NOT NULL CONSTRAINT DF_LandedCostAllocation_Status DEFAULT (1),
    StockAdjustmentId  int               NULL,
    ValidatedAt        datetime2(3)      NULL,
    ValidatedBy        int               NULL,
    CreatedAt          datetime2(3)      NOT NULL CONSTRAINT DF_LandedCostAllocation_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy          int               NOT NULL,
    CONSTRAINT CK_LandedCostAllocation_Basis CHECK (Basis BETWEEN 1 AND 5),
    CONSTRAINT CK_LandedCostAllocation_Status CHECK ([Status] IN (1, 3, 9))
);
GO

CREATE TABLE purch.LandedCostAllocationSource (
    AllocationId  bigint        NOT NULL CONSTRAINT FK_LandedCostAllocationSource_Allocation REFERENCES purch.LandedCostAllocation (Id),
    SourceLineId  bigint        NOT NULL,
    AmountRon     decimal(19,4) NOT NULL,
    CONSTRAINT PK_LandedCostAllocationSource PRIMARY KEY (AllocationId, SourceLineId)
);
GO

CREATE TABLE purch.LandedCostAllocationTarget (
    AllocationId   bigint        NOT NULL CONSTRAINT FK_LandedCostAllocationTarget_Allocation REFERENCES purch.LandedCostAllocation (Id),
    ReceiptLineId  bigint        NOT NULL CONSTRAINT FK_LandedCostAllocationTarget_Line REFERENCES purch.GoodsReceiptLine (Id),
    BasisValue     decimal(19,6) NOT NULL,
    AmountRon      decimal(19,4) NOT NULL,
    CONSTRAINT PK_LandedCostAllocationTarget PRIMARY KEY (AllocationId, ReceiptLineId)
);
GO

-- Dosarul de import (3.3), doar pentru urmarire. Status: 1 Comandat, 2 Expediat, 3 In vama, 4 Sosit, 5 Receptionat, 6 Costuri complete.
CREATE TABLE purch.ImportShipment (
    Id                   bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ImportShipment PRIMARY KEY,
    CompanyId            int               NOT NULL CONSTRAINT FK_ImportShipment_Company REFERENCES core.Company (Id),
    Number               nvarchar(30)      NOT NULL,
    PartnerId            int               NOT NULL CONSTRAINT FK_ImportShipment_Partner REFERENCES core.Partner (Id),
    Incoterm             char(3)           NULL CONSTRAINT FK_ImportShipment_DeliveryTerm REFERENCES core.DeliveryTerm (Code),
    IncotermPlace        nvarchar(100)     NULL,
    TransportModeCode    char(1)           NULL CONSTRAINT FK_ImportShipment_TransportMode REFERENCES core.TransportMode (Code),
    ContainerOrVehicleNo nvarchar(40)      NULL,
    Uit                  varchar(20)       NULL,
    Etd                  date              NULL,
    Eta                  date              NULL,
    ArrivedAt            date              NULL,
    [Status]             tinyint           NOT NULL CONSTRAINT DF_ImportShipment_Status DEFAULT (1),
    Notes                nvarchar(500)     NULL,
    CreatedAt            datetime2(3)      NOT NULL CONSTRAINT DF_ImportShipment_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy            int               NOT NULL,
    ModifiedAt           datetime2(3)      NULL,
    ModifiedBy           int               NULL,
    RowVersion           rowversion        NOT NULL,
    CONSTRAINT CK_ImportShipment_Status CHECK ([Status] BETWEEN 1 AND 6)
);
CREATE UNIQUE INDEX UX_ImportShipment_Number ON purch.ImportShipment (CompanyId, Number);
CREATE INDEX IX_ImportShipment_Status ON purch.ImportShipment (CompanyId, [Status], Eta);
GO

-- Documentele dosarului (comenzi, facturi, DVI, NIR-uri) si costurile asteptate, informative.
CREATE TABLE purch.ImportShipmentDocument (
    ShipmentId   bigint       NOT NULL CONSTRAINT FK_ImportShipmentDocument_Shipment REFERENCES purch.ImportShipment (Id),
    DocumentType varchar(40)  NOT NULL,
    DocumentId   bigint       NOT NULL,
    CONSTRAINT PK_ImportShipmentDocument PRIMARY KEY (ShipmentId, DocumentType, DocumentId)
);
CREATE INDEX IX_ImportShipmentDocument_Document ON purch.ImportShipmentDocument (DocumentType, DocumentId);
GO

CREATE TABLE purch.ImportShipmentExpectedCost (
    Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ImportShipmentExpectedCost PRIMARY KEY,
    ShipmentId       bigint            NOT NULL CONSTRAINT FK_ImportShipmentExpectedCost_Shipment REFERENCES purch.ImportShipment (Id),
    Component        tinyint           NOT NULL,
    Description      nvarchar(200)     NOT NULL,
    EstimatedRon     decimal(19,4)     NULL,
    InvoiceId        bigint            NULL CONSTRAINT FK_ImportShipmentExpectedCost_Invoice REFERENCES purch.SupplierInvoice (Id)
);
GO
