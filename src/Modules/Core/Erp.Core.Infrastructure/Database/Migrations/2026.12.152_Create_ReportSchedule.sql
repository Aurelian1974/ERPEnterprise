-- Trimiterea programata a rapoartelor (02.01, 3.5; A4.3): o programare leaga o vizualizare salvata (core.ReportView) de o frecventa, un format si destinatari.
-- Frequency: 1 zilnic, 2 saptamanal (DayOfWeek 1 luni … 7 duminica), 3 lunar (DayOfMonth 1–28). RunTime = ora locala (Europe/Bucharest); NextRunAt = urmatoarea
-- rulare, in UTC. IsActive = bifa de activare: o programare dezactivata nu ruleaza si pastreaza setarile. Format: 1 Excel, 2 CSV, 3 PDF.
-- LastStatus: 1 trimis, 2 omis (fara randuri, SendOnlyIfRows), 3 trimis partial (unii destinatari fara drept), 4 esuat.
CREATE TABLE core.ReportSchedule (
    Id             int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReportSchedule PRIMARY KEY,
    CompanyId      int               NOT NULL CONSTRAINT FK_ReportSchedule_Company REFERENCES core.Company (Id),
    ReportViewId   int               NOT NULL CONSTRAINT FK_ReportSchedule_View REFERENCES core.ReportView (Id),
    OwnerUserId    int               NOT NULL CONSTRAINT FK_ReportSchedule_Owner REFERENCES core.[User] (Id),
    Frequency      tinyint           NOT NULL,
    RunTime        time(0)           NOT NULL,
    [DayOfWeek]    tinyint           NULL,
    [DayOfMonth]   tinyint           NULL,
    Format         tinyint           NOT NULL,
    SendOnlyIfRows bit               NOT NULL CONSTRAINT DF_ReportSchedule_OnlyIfRows DEFAULT (0),
    IsActive       bit               NOT NULL CONSTRAINT DF_ReportSchedule_IsActive DEFAULT (1),
    NextRunAt      datetime2(3)      NULL,
    LastRunAt      datetime2(3)      NULL,
    LastStatus     tinyint           NULL,
    LastMessage    nvarchar(500)     NULL,
    CreatedAt      datetime2(3)      NOT NULL CONSTRAINT DF_ReportSchedule_CreatedAt DEFAULT (sysutcdatetime()),
    ModifiedAt     datetime2(3)      NULL,
    RowVersion     rowversion        NOT NULL,
    CONSTRAINT CK_ReportSchedule_Frequency CHECK (Frequency IN (1, 2, 3)),
    CONSTRAINT CK_ReportSchedule_Format CHECK (Format IN (1, 2, 3)),
    CONSTRAINT CK_ReportSchedule_Day CHECK ((Frequency = 1 AND [DayOfWeek] IS NULL AND [DayOfMonth] IS NULL)
        OR (Frequency = 2 AND [DayOfWeek] BETWEEN 1 AND 7 AND [DayOfMonth] IS NULL)
        OR (Frequency = 3 AND [DayOfMonth] BETWEEN 1 AND 28 AND [DayOfWeek] IS NULL)),
    CONSTRAINT CK_ReportSchedule_Status CHECK (LastStatus IS NULL OR LastStatus BETWEEN 1 AND 4)
);
CREATE INDEX IX_ReportSchedule_View ON core.ReportSchedule (ReportViewId);
CREATE INDEX IX_ReportSchedule_Due ON core.ReportSchedule (NextRunAt) WHERE IsActive = 1;
GO

CREATE TABLE core.ReportScheduleRecipient (
    ScheduleId int NOT NULL CONSTRAINT FK_ReportScheduleRecipient_Schedule REFERENCES core.ReportSchedule (Id),
    UserId     int NOT NULL CONSTRAINT FK_ReportScheduleRecipient_User REFERENCES core.[User] (Id),
    CONSTRAINT PK_ReportScheduleRecipient PRIMARY KEY (ScheduleId, UserId)
);
CREATE INDEX IX_ReportScheduleRecipient_User ON core.ReportScheduleRecipient (UserId);
GO
