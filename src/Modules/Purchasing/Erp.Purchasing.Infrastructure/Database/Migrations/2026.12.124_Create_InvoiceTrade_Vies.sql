-- Achizitii A6.2 (02.04, A6 3.5, 4.1, 4.1.1): setarile A6, verificarile VIES ale furnizorilor din UE si datele de comert exterior ale facturii de furnizor
-- (termenul de livrare, transportul, natura tranzactiei, tara de expediere, data livrarii si exigibilitatea TVA, verificarea VIES folosita si motivul taxarii
-- inverse pastrate cu un cod invalid), plus, pe linii, tara de origine, codul NC8, masa neta si cantitatea in UM suplimentara. Datele stau in tabele 1:1
-- langa factura, ca regulile A5 ale facturii sa ramana neatinse; le propune aplicatia la salvare, iar utilizatorul le corecteaza pe ciorna.

ALTER TABLE purch.PurchaseSettings ADD
    ImportCostRate                 tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_ImportCostRate DEFAULT (1),
    IntraEuCostRate                tinyint       NOT NULL CONSTRAINT DF_PurchaseSettings_IntraEuCostRate DEFAULT (1),
    WaitForCostsOnImportReceipt    bit           NOT NULL CONSTRAINT DF_PurchaseSettings_WaitForCosts DEFAULT (0),
    ViesCheckOnInvoice             bit           NOT NULL CONSTRAINT DF_PurchaseSettings_ViesCheck DEFAULT (1),
    DefaultCustomsBrokerId         int           NULL CONSTRAINT FK_PurchaseSettings_CustomsBroker REFERENCES core.Partner (Id),
    LandedCostAutoValidateBelowRon decimal(19,4) NOT NULL CONSTRAINT DF_PurchaseSettings_LandedCostAuto DEFAULT (500),
    CONSTRAINT CK_PurchaseSettings_ImportCostRate CHECK (ImportCostRate IN (1, 2)),
    CONSTRAINT CK_PurchaseSettings_IntraEuCostRate CHECK (IntraEuCostRate IN (1, 2));
GO

-- Verificarea VIES (A6 4.1, A6-A6): dovada pentru taxarea inversa. IsValid NULL = serviciul n-a raspuns (se reincearca la validare).
CREATE TABLE purch.ViesCheck (
    Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ViesCheck PRIMARY KEY,
    CompanyId     int               NOT NULL CONSTRAINT FK_ViesCheck_Company REFERENCES core.Company (Id),
    PartnerId     int               NOT NULL CONSTRAINT FK_ViesCheck_Partner REFERENCES core.Partner (Id),
    CountryCode   char(2)           NOT NULL,
    VatNumber     varchar(20)       NOT NULL,
    RequestDate   date              NOT NULL,
    IsValid       bit               NULL,
    TraderName    nvarchar(250)     NULL,
    TraderAddress nvarchar(500)     NULL,
    ConsultationNumber varchar(50)  NULL,
    ErrorMessage  nvarchar(500)     NULL,
    CheckedAt     datetime2(3)      NOT NULL CONSTRAINT DF_ViesCheck_CheckedAt DEFAULT (sysutcdatetime()),
    CheckedBy     int               NOT NULL
);
CREATE INDEX IX_ViesCheck_Partner ON purch.ViesCheck (PartnerId, CheckedAt DESC) INCLUDE (IsValid, RequestDate);
GO

CREATE TABLE purch.SupplierInvoiceTrade (
    InvoiceId             bigint         NOT NULL CONSTRAINT PK_SupplierInvoiceTrade PRIMARY KEY
                                         CONSTRAINT FK_SupplierInvoiceTrade_Invoice REFERENCES purch.SupplierInvoice (Id),
    Incoterm              char(3)        NULL CONSTRAINT FK_SupplierInvoiceTrade_DeliveryTerm REFERENCES core.DeliveryTerm (Code),
    IncotermPlace         nvarchar(100)  NULL,
    TransportModeCode     char(1)        NULL CONSTRAINT FK_SupplierInvoiceTrade_TransportMode REFERENCES core.TransportMode (Code),
    TransactionNatureCode varchar(3)     NULL CONSTRAINT FK_SupplierInvoiceTrade_TransactionNature REFERENCES core.TransactionNature (Code),
    ContainerOrVehicleNo  nvarchar(40)   NULL,
    DispatchCountryCode   char(2)        NULL CONSTRAINT FK_SupplierInvoiceTrade_Country REFERENCES core.Country (Code),
    SupplyDate            date           NULL,
    VatExigibilityDate    date           NULL,
    ViesCheckId           bigint         NULL CONSTRAINT FK_SupplierInvoiceTrade_Vies REFERENCES purch.ViesCheck (Id),
    ReverseChargeReason   nvarchar(500)  NULL,
    ReverseChargeApprovedBy int          NULL,
    ModifiedAt            datetime2(3)   NULL,
    ModifiedBy            int            NULL
);
GO

-- Pe numarul liniei, nu pe Id: salvarea facturii rescrie liniile (A5), iar datele raman cat timp linia are aceeasi varianta.
CREATE TABLE purch.SupplierInvoiceLineTrade (
    InvoiceId         bigint         NOT NULL CONSTRAINT FK_SupplierInvoiceLineTrade_Invoice REFERENCES purch.SupplierInvoice (Id),
    LineNumber        smallint       NOT NULL,
    ItemVariantId     int            NOT NULL,
    OriginCountryCode char(2)        NULL CONSTRAINT FK_SupplierInvoiceLineTrade_Country REFERENCES core.Country (Code),
    CnCode            varchar(10)    NULL CONSTRAINT CK_SupplierInvoiceLineTrade_Cn CHECK (CnCode NOT LIKE '%[^0-9]%' AND LEN(CnCode) IN (8, 10)),
    NetMassKg         decimal(19,6)  NULL,
    SupplementaryQty  decimal(19,6)  NULL,
    CONSTRAINT PK_SupplierInvoiceLineTrade PRIMARY KEY (InvoiceId, LineNumber)
);
GO

CREATE TYPE purch.InvoiceLineTradeList AS TABLE (
    LineId            bigint         NOT NULL PRIMARY KEY,
    OriginCountryCode char(2)        NULL,
    CnCode            varchar(10)    NULL,
    NetMassKg         decimal(19,6)  NULL,
    SupplementaryQty  decimal(19,6)  NULL
);
GO
