-- 02.15 M3.3 Citirile pentru amortizarea pe unitati produse (M3 3.3): o citire pe fisa si luna (unitatile folosite, contorul optional, sursa).
-- Cota lunii se scrie in planul fisei (fa.DepreciationSchedule) la salvarea citirii, ca generarea fisei lunare sa citeasca numai planul.

CREATE TABLE fa.AssetUsageReading (
    Id           bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AssetUsageReading PRIMARY KEY,
    AssetId      bigint            NOT NULL CONSTRAINT FK_AssetUsageReading_Asset REFERENCES fa.Asset(Id),
    PeriodMonth  date              NOT NULL CONSTRAINT CK_AssetUsageReading_Month CHECK (DAY(PeriodMonth) = 1),
    Units        decimal(19,4)     NOT NULL CONSTRAINT CK_AssetUsageReading_Units CHECK (Units >= 0),
    MeterValue   decimal(19,4)     NULL CONSTRAINT CK_AssetUsageReading_Meter CHECK (MeterValue >= 0),
    -- 1 Manual · 2 Import · 3 Eveniment (Productie, 02.08).
    Source       tinyint           NOT NULL CONSTRAINT CK_AssetUsageReading_Source CHECK (Source BETWEEN 1 AND 3),
    CreatedAt    datetime2(3)      NOT NULL CONSTRAINT DF_AssetUsageReading_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy    int               NOT NULL,
    ModifiedAt   datetime2(3)      NULL,
    ModifiedBy   int               NULL,
    RowVersion   rowversion        NOT NULL
);
CREATE UNIQUE INDEX UX_AssetUsageReading_Asset_Month ON fa.AssetUsageReading (AssetId, PeriodMonth);
CREATE INDEX IX_AssetUsageReading_Month ON fa.AssetUsageReading (PeriodMonth) INCLUDE (Units);
GO

-- Citirile salvate odata (ecranul m3-04 sau importul CSV): fisa dupa Id sau dupa numarul de inventar (SP-05).
CREATE TYPE fa.AssetUsageReadingList AS TABLE (
    RowNo            int             NOT NULL PRIMARY KEY,
    AssetId          bigint          NULL,
    InventoryNumber  nvarchar(30)    NULL,
    PeriodMonth      date            NOT NULL,
    Units            decimal(19,4)   NOT NULL,
    MeterValue       decimal(19,4)   NULL
);
GO
