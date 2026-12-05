-- Nomenclatoarele e-Factura ale Nucleului (02.03 Vanzari V5 3.7, 3.8; pasul V5.5):
-- - core.PublicHoliday: sarbatorile legale (Codul muncii art. 139), pentru zilele lucratoare (termenul e-Factura); seed 50_PublicHolidays.sql
--   pe 2026–2030, restul din Configurare › Sărbători legale.
-- - core.UneceUnit: codurile de unitate acceptate de EN 16931 (UN/ECE Rec. 20 cu Rec. 21, regula BR-CL-23), cu subsetul uzual; UM-urile
--   Nucleului (core.UnitOfMeasure.UneceCode) se leaga de el (50059). Seed 48_UneceUnits.sql.
-- - core.CpvCode: vocabularul CPV 2008 (Regulamentul (CE) 213/2008), pentru facturile catre autoritati; articolul primeste codul CPV
--   (BT-158 cu schema STI in UBL). Seed 49_CpvCode_2008.sql.

CREATE TABLE core.PublicHoliday (
    HolidayDate date          NOT NULL CONSTRAINT PK_PublicHoliday PRIMARY KEY,
    Name        nvarchar(150) NOT NULL,
    CreatedAt   datetime2(3)  NOT NULL CONSTRAINT DF_PublicHoliday_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy   int           NOT NULL
);
GO

CREATE TABLE core.UneceUnit (
    Code     varchar(3)    NOT NULL CONSTRAINT PK_UneceUnit PRIMARY KEY,
    Name     nvarchar(100) NULL,
    IsCommon bit           NOT NULL CONSTRAINT DF_UneceUnit_IsCommon DEFAULT (0)
);
GO

CREATE TABLE core.CpvCode (
    Code     varchar(10)   NOT NULL CONSTRAINT PK_CpvCode PRIMARY KEY,
    [Level]  tinyint       NOT NULL,
    NameRo   nvarchar(400) NOT NULL,
    NameEn   nvarchar(400) NOT NULL,
    IsActive bit           NOT NULL CONSTRAINT DF_CpvCode_IsActive DEFAULT (1),
    CONSTRAINT CK_CpvCode_Format CHECK (Code LIKE '[0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]-[0-9]')
);
GO

ALTER TABLE core.Item ADD CpvCode varchar(10) NULL CONSTRAINT FK_Item_CpvCode REFERENCES core.CpvCode (Code);
GO
