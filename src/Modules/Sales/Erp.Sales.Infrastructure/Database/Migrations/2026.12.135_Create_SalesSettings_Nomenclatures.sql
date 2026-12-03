-- Vanzari V1.1 (02.03, V1 3.8, 3.9 si 7): setarile de vanzari ale firmei si nomenclatoarele vanzarilor (grupele comerciale, canalele, modurile de
-- livrare, motivele). Conditiile clientului, catalogul, agentii, zonele si creditul vin la V1.2–V1.3. DefaultDeliveryWarehouseId nu are cheie straina:
-- gestiunile sunt ale Stocurilor si se verifica la salvare (ca la Achizitii). Nomenclatoarele sunt ale instalarii (fara CompanyId, ca in V1 7);
-- IsSystem marcheaza valorile livrate prin seed (MIG-06), care se pot dezactiva, dar nu sterge.

CREATE TABLE sales.SalesSettings (
    Id                            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesSettings PRIMARY KEY,
    CompanyId                     int               NOT NULL CONSTRAINT FK_SalesSettings_Company REFERENCES core.Company (Id),
    AllowInvoiceWithDelivery      bit               NOT NULL CONSTRAINT DF_SalesSettings_AllowInvoiceWithDelivery DEFAULT (1),
    AllowAdvanceInvoices          bit               NOT NULL CONSTRAINT DF_SalesSettings_AllowAdvanceInvoices DEFAULT (1),
    DeliveryTolerancePct          decimal(9,4)      NOT NULL CONSTRAINT DF_SalesSettings_DeliveryTolerancePct DEFAULT (0),
    UnderDeliveryAutoClosePct     decimal(9,4)      NOT NULL CONSTRAINT DF_SalesSettings_UnderDeliveryAutoClosePct DEFAULT (0),
    ReserveOnConfirm              bit               NOT NULL CONSTRAINT DF_SalesSettings_ReserveOnConfirm DEFAULT (1),
    ReservationExpiryDays         smallint          NOT NULL CONSTRAINT DF_SalesSettings_ReservationExpiryDays DEFAULT (14),
    CreditCheckMode               tinyint           NOT NULL CONSTRAINT DF_SalesSettings_CreditCheckMode DEFAULT (2),
    CreditCheckPoints             tinyint           NOT NULL CONSTRAINT DF_SalesSettings_CreditCheckPoints DEFAULT (5),
    CreditExposureIncludesOrders  bit               NOT NULL CONSTRAINT DF_SalesSettings_CreditExposureIncludesOrders DEFAULT (1),
    OverdueBlockDays              smallint          NOT NULL CONSTRAINT DF_SalesSettings_OverdueBlockDays DEFAULT (30),
    CreditReleaseValidHours       smallint          NOT NULL CONSTRAINT DF_SalesSettings_CreditReleaseValidHours DEFAULT (48),
    QuoteValidityDays             smallint          NOT NULL CONSTRAINT DF_SalesSettings_QuoteValidityDays DEFAULT (30),
    RequiresCustomerOrderRef      bit               NOT NULL CONSTRAINT DF_SalesSettings_RequiresCustomerOrderRef DEFAULT (0),
    DefaultInvoiceGrouping        tinyint           NOT NULL CONSTRAINT DF_SalesSettings_DefaultInvoiceGrouping DEFAULT (1),
    UninvoicedDeliveryAlertDays   smallint          NOT NULL CONSTRAINT DF_SalesSettings_UninvoicedDeliveryAlertDays DEFAULT (5),
    MaxPaymentTermDays            smallint          NOT NULL CONSTRAINT DF_SalesSettings_MaxPaymentTermDays DEFAULT (60),
    DefaultDeliveryWarehouseId    int               NULL,
    DefaultPaymentMethodId        int               NULL CONSTRAINT FK_SalesSettings_PaymentMethod REFERENCES core.PaymentMethod (Id),
    EInvoiceSendDeadlineDays      tinyint           NOT NULL CONSTRAINT DF_SalesSettings_EInvoiceSendDeadlineDays DEFAULT (5),
    EInvoiceDeadlineKind          tinyint           NOT NULL CONSTRAINT DF_SalesSettings_EInvoiceDeadlineKind DEFAULT (1),
    EInvoiceCreditNoteFormat      smallint          NOT NULL CONSTRAINT DF_SalesSettings_EInvoiceCreditNoteFormat DEFAULT (381),
    CreatedAt                     datetime2(3)      NOT NULL CONSTRAINT DF_SalesSettings_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy                     int               NOT NULL,
    ModifiedAt                    datetime2(3)      NULL,
    ModifiedBy                    int               NULL,
    RowVersion                    rowversion        NOT NULL,
    CONSTRAINT UQ_SalesSettings_Company UNIQUE (CompanyId),
    CONSTRAINT CK_SalesSettings_Pct CHECK (DeliveryTolerancePct BETWEEN 0 AND 100 AND UnderDeliveryAutoClosePct BETWEEN 0 AND 100),
    CONSTRAINT CK_SalesSettings_Credit CHECK (CreditCheckMode IN (0, 1, 2) AND CreditCheckPoints BETWEEN 0 AND 7 AND OverdueBlockDays >= 0
        AND CreditReleaseValidHours > 0 AND (CreditCheckMode <> 2 OR CreditCheckPoints > 0)),
    CONSTRAINT CK_SalesSettings_Days CHECK (ReservationExpiryDays > 0 AND QuoteValidityDays > 0 AND UninvoicedDeliveryAlertDays >= 0 AND MaxPaymentTermDays >= 0),
    CONSTRAINT CK_SalesSettings_Grouping CHECK (DefaultInvoiceGrouping BETWEEN 1 AND 5),
    CONSTRAINT CK_SalesSettings_EInvoice CHECK (EInvoiceSendDeadlineDays > 0 AND EInvoiceDeadlineKind IN (1, 2) AND EInvoiceCreditNoteFormat IN (380, 381))
);
GO

-- Grupa comerciala (V1 3.8): valorile implicite pentru clientii grupei (termen, mod de credit, modalitate de plata; lista de preturi din V2).
CREATE TABLE sales.CustomerGroup (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CustomerGroup PRIMARY KEY,
    Code             nvarchar(20)      NOT NULL,
    CodeKey          AS UPPER(Code) PERSISTED,
    Name             nvarchar(100)     NOT NULL,
    PriceListId      int               NULL,   -- cheie straina spre sales.PriceList, adaugata de migrarea V2
    PaymentTermDays  smallint          NULL,
    CreditCheckMode  tinyint           NULL,
    PaymentMethodId  int               NULL CONSTRAINT FK_CustomerGroup_PaymentMethod REFERENCES core.PaymentMethod (Id),
    IsSystem         bit               NOT NULL CONSTRAINT DF_CustomerGroup_IsSystem DEFAULT (0),
    IsActive         bit               NOT NULL CONSTRAINT DF_CustomerGroup_IsActive DEFAULT (1),
    CreatedAt        datetime2(3)      NOT NULL CONSTRAINT DF_CustomerGroup_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy        int               NOT NULL,
    ModifiedAt       datetime2(3)      NULL,
    ModifiedBy       int               NULL,
    RowVersion       rowversion        NOT NULL,
    CONSTRAINT CK_CustomerGroup_Terms CHECK ((PaymentTermDays IS NULL OR PaymentTermDays BETWEEN 0 AND 365) AND (CreditCheckMode IS NULL OR CreditCheckMode IN (0, 1, 2)))
);
CREATE UNIQUE INDEX UX_CustomerGroup_Code ON sales.CustomerGroup (CodeKey);
GO

CREATE TABLE sales.SalesChannel (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SalesChannel PRIMARY KEY,
    Code        nvarchar(20)      NOT NULL,
    CodeKey     AS UPPER(Code) PERSISTED,
    Name        nvarchar(100)     NOT NULL,
    IsSystem    bit               NOT NULL CONSTRAINT DF_SalesChannel_IsSystem DEFAULT (0),
    IsActive    bit               NOT NULL CONSTRAINT DF_SalesChannel_IsActive DEFAULT (1),
    CreatedAt   datetime2(3)      NOT NULL CONSTRAINT DF_SalesChannel_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy   int               NOT NULL,
    ModifiedAt  datetime2(3)      NULL,
    ModifiedBy  int               NULL,
    RowVersion  rowversion        NOT NULL
);
CREATE UNIQUE INDEX UX_SalesChannel_Code ON sales.SalesChannel (CodeKey);
GO

-- Modul de livrare: Kind 1 ridicare de client · 2 transport propriu · 3 curier · 4 transportator tert; RequiresVehicle cere numarul de
-- inmatriculare pe aviz (si pentru e-Transport, V4).
CREATE TABLE sales.ShippingMethod (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ShippingMethod PRIMARY KEY,
    Code             nvarchar(20)      NOT NULL,
    CodeKey          AS UPPER(Code) PERSISTED,
    Name             nvarchar(100)     NOT NULL,
    Kind             tinyint           NOT NULL,
    RequiresVehicle  bit               NOT NULL CONSTRAINT DF_ShippingMethod_RequiresVehicle DEFAULT (0),
    IsSystem         bit               NOT NULL CONSTRAINT DF_ShippingMethod_IsSystem DEFAULT (0),
    IsActive         bit               NOT NULL CONSTRAINT DF_ShippingMethod_IsActive DEFAULT (1),
    CreatedAt        datetime2(3)      NOT NULL CONSTRAINT DF_ShippingMethod_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy        int               NOT NULL,
    ModifiedAt       datetime2(3)      NULL,
    ModifiedBy       int               NULL,
    RowVersion       rowversion        NOT NULL,
    CONSTRAINT CK_ShippingMethod_Kind CHECK (Kind BETWEEN 1 AND 4)
);
CREATE UNIQUE INDEX UX_ShippingMethod_Code ON sales.ShippingMethod (CodeKey);
GO

-- Motivele cerute de flux (V1 3.8): Kind 1 oferta pierduta · 2 inchidere linie de comanda · 3 retur · 4 storno · 5 deblocare credit ·
-- 6 exceptie de pret · 7 anulare document · 8 diferenta la pregatire sau la livrare. Codul e unic pe tip.
CREATE TABLE sales.ReasonCode (
    Id            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReasonCode PRIMARY KEY,
    Kind          tinyint           NOT NULL,
    Code          nvarchar(20)      NOT NULL,
    CodeKey       AS UPPER(Code) PERSISTED,
    Name          nvarchar(150)     NOT NULL,
    RequiresNote  bit               NOT NULL CONSTRAINT DF_ReasonCode_RequiresNote DEFAULT (0),
    IsSystem      bit               NOT NULL CONSTRAINT DF_ReasonCode_IsSystem DEFAULT (0),
    IsActive      bit               NOT NULL CONSTRAINT DF_ReasonCode_IsActive DEFAULT (1),
    CreatedAt     datetime2(3)      NOT NULL CONSTRAINT DF_ReasonCode_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy     int               NOT NULL,
    ModifiedAt    datetime2(3)      NULL,
    ModifiedBy    int               NULL,
    RowVersion    rowversion        NOT NULL,
    CONSTRAINT CK_ReasonCode_Kind CHECK (Kind BETWEEN 1 AND 8)
);
CREATE UNIQUE INDEX UX_ReasonCode_Code ON sales.ReasonCode (Kind, CodeKey);
GO
