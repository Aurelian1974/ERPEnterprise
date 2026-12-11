-- 02.15 M6 Obiectele de inventar in folosinta, pasul M6.7 (M6 3.6; decizia 9): bunurile tertilor folosite de firma, in afara bilantului. Felul 1:
-- luate cu chirie sau in leasing operational (8031); felul 2: primite in pastrare, custodie sau comodat (8033). Proprietarul, contractul (numar,
-- perioada), valoarea declarata, locul si persoana, numarul de inventar optional. Status: 1 In evidenta · 2 Restituit · 9 Anulat; intrarea, restituirea
-- si anularea publica BunTertMiscat cu nota in partida simpla.

CREATE TABLE fa.ThirdPartyAsset (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ThirdPartyAsset PRIMARY KEY,
    CompanyId             int               NOT NULL CONSTRAINT FK_ThirdPartyAsset_Company REFERENCES core.Company(Id),
    Kind                  tinyint           NOT NULL CONSTRAINT CK_ThirdPartyAsset_Kind CHECK (Kind IN (1, 2)),
    InventoryNumber       nvarchar(30)      NULL,
    InventoryNumberKey    AS UPPER(InventoryNumber) PERSISTED,
    Name                  nvarchar(200)     NOT NULL,
    OwnerPartnerId        int               NOT NULL CONSTRAINT FK_ThirdPartyAsset_Owner REFERENCES core.Partner(Id),
    ContractNumber        nvarchar(60)      NULL,
    ContractStart         date              NULL,
    ContractEnd           date              NULL,
    DeclaredValue         decimal(19,2)     NOT NULL CONSTRAINT CK_ThirdPartyAsset_Value CHECK (DeclaredValue >= 0),
    LocationId            int               NOT NULL CONSTRAINT FK_ThirdPartyAsset_Location REFERENCES core.Location(Id),
    EmployeeId            int               NULL CONSTRAINT FK_ThirdPartyAsset_Employee REFERENCES core.Employee(Id),
    ReceivedOn            date              NOT NULL,
    ReturnedOn            date              NULL,
    Status                tinyint           NOT NULL CONSTRAINT DF_ThirdPartyAsset_Status DEFAULT (1)
                                            CONSTRAINT CK_ThirdPartyAsset_Status CHECK (Status IN (1, 2, 9)),
    Notes                 nvarchar(500)     NULL,
    CreatedAt             datetime2(3)      NOT NULL CONSTRAINT DF_ThirdPartyAsset_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy             int               NOT NULL,
    ModifiedAt            datetime2(3)      NULL,
    ModifiedBy            int               NULL,
    RowVersion            rowversion        NOT NULL,
    CONSTRAINT CK_ThirdPartyAsset_Contract CHECK (ContractEnd IS NULL OR ContractStart IS NULL OR ContractEnd >= ContractStart),
    CONSTRAINT CK_ThirdPartyAsset_Returned CHECK ((Status = 2 AND ReturnedOn IS NOT NULL AND ReturnedOn >= ReceivedOn) OR (Status <> 2 AND ReturnedOn IS NULL))
);
CREATE UNIQUE INDEX UX_ThirdPartyAsset_Number ON fa.ThirdPartyAsset (CompanyId, InventoryNumberKey) WHERE InventoryNumber IS NOT NULL;
CREATE INDEX IX_ThirdPartyAsset_Company_Status ON fa.ThirdPartyAsset (CompanyId, Status) INCLUDE (OwnerPartnerId, ContractEnd);
CREATE INDEX IX_ThirdPartyAsset_Owner ON fa.ThirdPartyAsset (OwnerPartnerId);
CREATE INDEX IX_ThirdPartyAsset_Location ON fa.ThirdPartyAsset (LocationId);
CREATE INDEX IX_ThirdPartyAsset_Employee ON fa.ThirdPartyAsset (EmployeeId) WHERE EmployeeId IS NOT NULL;
GO
