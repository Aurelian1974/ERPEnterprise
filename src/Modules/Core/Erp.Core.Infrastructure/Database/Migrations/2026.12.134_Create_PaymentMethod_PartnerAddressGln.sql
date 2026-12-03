-- Vanzari V1.1 (02.03, V1 3.8 si 9, precizarile la Nucleu 3.5): codurile UNCL 4461 acceptate de e-Factura (seed, doar din kit), modalitatile de plata
-- ale instalarii, comune Vanzarilor, Achizitiilor si Finantelor, si codul GLN al adresei partenerului (DeliveryLocation/ID, schema 0088).

CREATE TABLE core.PaymentMeansCode (
    Code       varchar(3)        NOT NULL CONSTRAINT PK_PaymentMeansCode PRIMARY KEY,
    NameRo     nvarchar(100)     NOT NULL,
    NameEn     nvarchar(100)     NOT NULL,
    IsActive   bit               NOT NULL CONSTRAINT DF_PaymentMeansCode_IsActive DEFAULT (1),
    CreatedAt  datetime2(3)      NOT NULL CONSTRAINT DF_PaymentMeansCode_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy  int               NOT NULL,
    ModifiedAt datetime2(3)      NULL,
    ModifiedBy int               NULL
);
GO

-- Kind: 1 numerar · 2 banca · 3 card · 4 compensare · 5 efect comercial · 6 ramburs prin curier · 7 altul.
CREATE TABLE core.PaymentMethod (
    Id                       int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PaymentMethod PRIMARY KEY,
    Code                     nvarchar(20)      NOT NULL,
    CodeKey                  AS UPPER(Code) PERSISTED,
    Name                     nvarchar(100)     NOT NULL,
    PaymentMeansCode         varchar(3)        NOT NULL CONSTRAINT FK_PaymentMethod_MeansCode REFERENCES core.PaymentMeansCode (Code),
    Kind                     tinyint           NOT NULL,
    RequiresImmediatePayment bit               NOT NULL CONSTRAINT DF_PaymentMethod_Immediate DEFAULT (0),
    IsSystem                 bit               NOT NULL CONSTRAINT DF_PaymentMethod_IsSystem DEFAULT (0),
    IsActive                 bit               NOT NULL CONSTRAINT DF_PaymentMethod_IsActive DEFAULT (1),
    SortOrder                int               NOT NULL CONSTRAINT DF_PaymentMethod_SortOrder DEFAULT (100),
    CreatedAt                datetime2(3)      NOT NULL CONSTRAINT DF_PaymentMethod_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy                int               NOT NULL,
    ModifiedAt               datetime2(3)      NULL,
    ModifiedBy               int               NULL,
    RowVersion               rowversion        NOT NULL,
    CONSTRAINT CK_PaymentMethod_Kind CHECK (Kind BETWEEN 1 AND 7)
);
CREATE UNIQUE INDEX UX_PaymentMethod_Code ON core.PaymentMethod (CodeKey);
GO

ALTER TABLE core.PartnerAddress ADD Gln varchar(13) NULL
    CONSTRAINT CK_PartnerAddress_Gln CHECK (Gln IS NULL OR (LEN(Gln) = 13 AND Gln NOT LIKE '%[^0-9]%'));
GO
CREATE UNIQUE INDEX UX_PartnerAddress_Gln ON core.PartnerAddress (Gln) WHERE Gln IS NOT NULL;
GO
