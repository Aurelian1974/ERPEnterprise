-- 02.02 Contabilitate, C1 4.4 pasul 2 si 7: recalcularea maparii ca job de fundal si vederea indexata a balantei alternative.
-- fin.AltMappingRequest e cererea de recalculare (plan, interval), cu lunile ei in fin.AltMappingRequestMonth; jobul din Erp.Worker ia cate o
-- luna a unei firme pe tranzactie (fin.usp_AltMappingRequest_RunNext). Starea: 1 in asteptare, 2 in lucru, 3 terminata, 4 esuata.
-- Starea lunii: 0 de facut, 1 recalculata, 2 sarita (inghetata).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;

CREATE TABLE fin.AltMappingRequest (
    Id             int IDENTITY(1,1) NOT NULL CONSTRAINT PK_AltMappingRequest PRIMARY KEY,
    ChartId        int            NOT NULL CONSTRAINT FK_AltMappingRequest_Chart REFERENCES fin.ChartOfAccounts (Id),
    CompanyId      int            NOT NULL CONSTRAINT FK_AltMappingRequest_Company REFERENCES core.Company (Id),
    FromDate       date           NOT NULL,
    ToDate         date           NOT NULL,
    Status         tinyint        NOT NULL CONSTRAINT DF_AltMappingRequest_Status DEFAULT (1),
    MonthsTotal    int            NOT NULL,
    MonthsDone     int            NOT NULL CONSTRAINT DF_AltMappingRequest_MonthsDone DEFAULT (0),
    MonthsSkipped  int            NOT NULL CONSTRAINT DF_AltMappingRequest_MonthsSkipped DEFAULT (0),
    LineCount      int            NOT NULL CONSTRAINT DF_AltMappingRequest_LineCount DEFAULT (0),
    ErrorMessage   nvarchar(400)  NULL,
    StartedAt      datetime2(3)   NULL,
    FinishedAt     datetime2(3)   NULL,
    CreatedAt      datetime2(3)   NOT NULL CONSTRAINT DF_AltMappingRequest_CreatedAt DEFAULT (sysutcdatetime()),
    CreatedBy      int            NOT NULL,
    ModifiedAt     datetime2(3)   NULL,
    ModifiedBy     int            NULL,
    RowVersion     rowversion     NOT NULL,
    CONSTRAINT CK_AltMappingRequest_Status CHECK (Status IN (1, 2, 3, 4)),
    CONSTRAINT CK_AltMappingRequest_Interval CHECK (ToDate >= FromDate)
);
CREATE INDEX IX_AltMappingRequest_Chart ON fin.AltMappingRequest (ChartId, Id DESC);
CREATE INDEX IX_AltMappingRequest_CompanyId ON fin.AltMappingRequest (CompanyId);
CREATE INDEX IX_AltMappingRequest_Open ON fin.AltMappingRequest (Id) INCLUDE (ChartId, CompanyId) WHERE Status IN (1, 2);

CREATE TABLE fin.AltMappingRequestMonth (
    RequestId      int            NOT NULL CONSTRAINT FK_AltMappingRequestMonth_Request REFERENCES fin.AltMappingRequest (Id),
    CompanyId      int            NOT NULL CONSTRAINT FK_AltMappingRequestMonth_Company REFERENCES core.Company (Id),
    PeriodYear     smallint       NOT NULL,
    PeriodMonth    tinyint        NOT NULL,
    Status         tinyint        NOT NULL CONSTRAINT DF_AltMappingRequestMonth_Status DEFAULT (0),
    LineCount      int            NOT NULL CONSTRAINT DF_AltMappingRequestMonth_LineCount DEFAULT (0),
    UnmappedCount  int            NOT NULL CONSTRAINT DF_AltMappingRequestMonth_UnmappedCount DEFAULT (0),
    RunId          int            NULL CONSTRAINT FK_AltMappingRequestMonth_Run REFERENCES fin.AltMappingRun (Id),
    CONSTRAINT PK_AltMappingRequestMonth PRIMARY KEY (RequestId, CompanyId, PeriodYear, PeriodMonth),
    CONSTRAINT CK_AltMappingRequestMonth_Status CHECK (Status IN (0, 1, 2))
);
CREATE INDEX IX_AltMappingRequestMonth_CompanyId ON fin.AltMappingRequestMonth (CompanyId);
CREATE INDEX IX_AltMappingRequestMonth_RunId ON fin.AltMappingRequestMonth (RunId) WHERE RunId IS NOT NULL;
GO

-- C1 7: balanta pe plan alternativ citeste lunile intregi din vedere, nu liniile (SQL-16). Pe langa cheia (plan, firma, an, luna, cont tinta),
-- vederea pastreaza felul notei si tipul documentului sursa, ca balanta sa poata exclude notele de inchidere (fara impozitul pe profit).
CREATE VIEW fin.v_AltAccountMonth
WITH SCHEMABINDING
AS
    SELECT m.ChartId, m.CompanyId, m.PeriodYear, m.PeriodMonth, m.TargetAccountId, e.SourceKind, e.SourceDocumentType,
        SUM(CASE WHEN m.Side = 1 THEN m.AmountRon ELSE CAST(0 AS decimal(19,2)) END) AS DebitRon,
        SUM(CASE WHEN m.Side = 2 THEN m.AmountRon ELSE CAST(0 AS decimal(19,2)) END) AS CreditRon,
        COUNT_BIG(*) AS RowCnt
    FROM fin.JournalLineAltAccount AS m
    JOIN fin.JournalLine AS l ON l.Id = m.JournalLineId
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    WHERE e.Status >= 2
    GROUP BY m.ChartId, m.CompanyId, m.PeriodYear, m.PeriodMonth, m.TargetAccountId, e.SourceKind, e.SourceDocumentType;
GO

CREATE UNIQUE CLUSTERED INDEX UX_v_AltAccountMonth ON fin.v_AltAccountMonth
    (ChartId, CompanyId, PeriodYear, PeriodMonth, TargetAccountId, SourceKind, SourceDocumentType);
GO

-- Recalcularea unei luni trece in fin.usp_AltMappingRequest_RunNext (jobul de fundal); procedura sincrona veche nu mai e folosita.
DROP PROCEDURE IF EXISTS fin.usp_AltMapping_Recalculate;
