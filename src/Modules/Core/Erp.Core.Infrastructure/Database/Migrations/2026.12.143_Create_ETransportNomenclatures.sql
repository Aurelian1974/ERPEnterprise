-- Nomenclatoarele e-Transport (02.03 V4 3.7, decizia 11; folosite de Vanzari, Stocuri S2 si Achizitii A4): tipul operatiunii si scopurile permise pe
-- fiecare tip, cu codurile din schema declaratiei ANAF. Doar din kit (seed-ul 46_ETransport.sql, MERGE pe cod); codurile se verifica la fiecare
-- versiune a schemei.

CREATE TABLE core.ETransportOperationType (
    Code       varchar(3)        NOT NULL CONSTRAINT PK_ETransportOperationType PRIMARY KEY,
    Name       nvarchar(150)     NOT NULL,
    Scope      tinyint           NOT NULL,
    IsActive   bit               NOT NULL CONSTRAINT DF_ETransportOperationType_IsActive DEFAULT (1),
    CreatedAt  datetime2(3)      NOT NULL CONSTRAINT DF_ETransportOperationType_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy  int               NOT NULL,
    ModifiedAt datetime2(3)      NULL,
    ModifiedBy int               NULL,
    CONSTRAINT CK_ETransportOperationType_Scope CHECK (Scope IN (1, 2, 3))
);
GO

CREATE TABLE core.ETransportPurpose (
    OperationTypeCode varchar(3)    NOT NULL CONSTRAINT FK_ETransportPurpose_Operation REFERENCES core.ETransportOperationType (Code),
    Code              varchar(4)    NOT NULL,
    Name              nvarchar(150) NOT NULL,
    IsActive          bit           NOT NULL CONSTRAINT DF_ETransportPurpose_IsActive DEFAULT (1),
    CreatedAt         datetime2(3)  NOT NULL CONSTRAINT DF_ETransportPurpose_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy         int           NOT NULL,
    ModifiedAt        datetime2(3)  NULL,
    ModifiedBy        int           NULL,
    CONSTRAINT PK_ETransportPurpose PRIMARY KEY (OperationTypeCode, Code)
);
GO
