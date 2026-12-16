-- Achizitii A7 (02.04, A7 3.2 si 5.2): evenimentele de calitate ale furnizorului venite din Stocuri S4, pentru nota de calitate din performanta lunara.
-- Kind: 1 lot respins din carantina (LotStareSchimbata, din carantina in blocat), 2 retragere cu sursa „furnizorul” (RetragereValidata).
-- SourceId: lotul (Kind 1) sau retragerea (Kind 2); un lot si o retragere se noteaza o singura data. EventDate: ziua Romaniei a evenimentului.
-- SQL-19, exceptie: jurnal scris numai de consumatorii evenimentelor (lucru de sistem, fara utilizator) si niciodata editat, deci fara
-- CreatedBy, fara ModifiedAt/ModifiedBy si fara RowVersion; momentul scrierii e CreatedAt.

CREATE TABLE purch.SupplierQualityEvent (
    Id         bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupplierQualityEvent PRIMARY KEY,
    CompanyId  int           NOT NULL CONSTRAINT FK_SupplierQualityEvent_Company REFERENCES core.Company (Id),
    PartnerId  int           NOT NULL CONSTRAINT FK_SupplierQualityEvent_Partner REFERENCES core.Partner (Id),
    Kind       tinyint       NOT NULL CONSTRAINT CK_SupplierQualityEvent_Kind CHECK (Kind IN (1, 2)),
    SourceId   int           NOT NULL,
    Reference  nvarchar(60)  NULL,
    EventDate  date          NOT NULL,
    CreatedAt  datetime2(3)  NOT NULL CONSTRAINT DF_SupplierQualityEvent_CreatedAt DEFAULT (SYSUTCDATETIME())
);
CREATE UNIQUE INDEX UX_SupplierQualityEvent_Source ON purch.SupplierQualityEvent (CompanyId, Kind, SourceId);
CREATE INDEX IX_SupplierQualityEvent_Partner ON purch.SupplierQualityEvent (CompanyId, PartnerId, EventDate) INCLUDE (Kind);
CREATE INDEX IX_SupplierQualityEvent_Month ON purch.SupplierQualityEvent (CompanyId, EventDate) INCLUDE (PartnerId, Kind);
GO
