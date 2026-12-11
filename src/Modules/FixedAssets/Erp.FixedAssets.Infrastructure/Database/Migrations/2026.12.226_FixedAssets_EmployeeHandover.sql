-- 02.15 M6 Obiectele de inventar in folosinta, pasul M6.6 (M6 3.5, 4.3; decizia 7): predarea la plecarea angajatului (PLP). Antetul cu persoana,
-- data plecarii si suma de retinut la inchidere; pozitiile sunt mijloacele fixe in raspunderea ei si obiectele de inventar in folosinta ei la deschidere,
-- fiecare cu rezolvarea (1 predat succesorului, 2 restituit, 3 ramane pe locatie, 4 lipsa, 5 casat) si documentul care o face (BMF, OBT, OBR, OBC,
-- IMF). Status: 1 Deschisa · 3 Inchisa · 9 Anulata; cel mult o predare deschisa pe persoana (65761).

CREATE TABLE fa.EmployeeHandover (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_EmployeeHandover PRIMARY KEY,
    CompanyId             int               NOT NULL CONSTRAINT FK_EmployeeHandover_Company REFERENCES core.Company(Id),
    EmployeeId            int               NOT NULL CONSTRAINT FK_EmployeeHandover_Employee REFERENCES core.Employee(Id),
    Number                nvarchar(30)      NOT NULL,
    NumberKey             AS UPPER(Number) PERSISTED,
    OpenedOn              date              NOT NULL,
    LeaveDate             date              NOT NULL,
    SuccessorEmployeeId   int               NULL CONSTRAINT FK_EmployeeHandover_Successor REFERENCES core.Employee(Id),
    Status                tinyint           NOT NULL CONSTRAINT DF_EmployeeHandover_Status DEFAULT (1)
                                            CONSTRAINT CK_EmployeeHandover_Status CHECK (Status IN (1, 3, 9)),
    ChargeTotal           decimal(19,2)     NULL,
    Notes                 nvarchar(500)     NULL,
    ClosedAt              datetime2(3)      NULL,
    ClosedBy              int               NULL,
    CreatedAt             datetime2(3)      NOT NULL CONSTRAINT DF_EmployeeHandover_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy             int               NOT NULL,
    ModifiedAt            datetime2(3)      NULL,
    ModifiedBy            int               NULL,
    RowVersion            rowversion        NOT NULL
);
CREATE UNIQUE INDEX UX_EmployeeHandover_Number ON fa.EmployeeHandover (CompanyId, NumberKey);
CREATE UNIQUE INDEX UX_EmployeeHandover_Open ON fa.EmployeeHandover (CompanyId, EmployeeId) WHERE Status = 1;
CREATE INDEX IX_EmployeeHandover_Employee ON fa.EmployeeHandover (EmployeeId);
CREATE INDEX IX_EmployeeHandover_Successor ON fa.EmployeeHandover (SuccessorEmployeeId) WHERE SuccessorEmployeeId IS NOT NULL;
GO

CREATE TABLE fa.EmployeeHandoverItem (
    Id                    bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_EmployeeHandoverItem PRIMARY KEY,
    EmployeeHandoverId    bigint            NOT NULL CONSTRAINT FK_EmployeeHandoverItem_Handover REFERENCES fa.EmployeeHandover(Id),
    AssetId               bigint            NULL CONSTRAINT FK_EmployeeHandoverItem_Asset REFERENCES fa.Asset(Id),
    InUseRecordId         bigint            NULL CONSTRAINT FK_EmployeeHandoverItem_Record REFERENCES fa.InUseRecord(Id),
    Quantity              decimal(19,6)     NOT NULL,
    Value                 decimal(19,2)     NOT NULL,
    Resolution            tinyint           NULL CONSTRAINT CK_EmployeeHandoverItem_Resolution CHECK (Resolution IN (1, 2, 3, 4, 5)),
    ResolutionDocumentType varchar(60)      NULL,
    ResolutionDocumentId  bigint            NULL,
    CONSTRAINT CK_EmployeeHandoverItem_Target CHECK ((AssetId IS NULL AND InUseRecordId IS NOT NULL) OR (AssetId IS NOT NULL AND InUseRecordId IS NULL)),
    CONSTRAINT CK_EmployeeHandoverItem_Document CHECK ((ResolutionDocumentType IS NULL AND ResolutionDocumentId IS NULL)
        OR (ResolutionDocumentType IS NOT NULL AND ResolutionDocumentId IS NOT NULL AND Resolution IS NOT NULL))
);
CREATE INDEX IX_EmployeeHandoverItem_Handover ON fa.EmployeeHandoverItem (EmployeeHandoverId);
CREATE INDEX IX_EmployeeHandoverItem_Asset ON fa.EmployeeHandoverItem (AssetId) WHERE AssetId IS NOT NULL;
CREATE INDEX IX_EmployeeHandoverItem_Record ON fa.EmployeeHandoverItem (InUseRecordId) WHERE InUseRecordId IS NOT NULL;
CREATE INDEX IX_EmployeeHandoverItem_Document ON fa.EmployeeHandoverItem (ResolutionDocumentType, ResolutionDocumentId) WHERE ResolutionDocumentId IS NOT NULL;
GO
