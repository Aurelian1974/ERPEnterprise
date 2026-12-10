-- 02.15 M3.2 Planul de amortizare (M3 3.1): un rand pe regim al fisei si luna calendaristica, cu versiuni. Planul se calculeaza in C# (calculatorul,
-- NET-14) si se scrie prin fa.usp_DepreciationSchedule_Replace; o versiune noua inlocuieste lunile de la luna ei inainte, lunile anterioare raman
-- (IsCurrent = 1), iar randurile inlocuite raman pentru istoric (IsCurrent = 0). Generarea fisei lunare (M3.4) citeste numai planul curent.

CREATE TABLE fa.DepreciationSchedule (
    Id                  bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DepreciationSchedule PRIMARY KEY,
    AssetBookId         bigint            NOT NULL CONSTRAINT FK_DepreciationSchedule_AssetBook REFERENCES fa.AssetBook(Id),
    PeriodMonth         date              NOT NULL,
    MonthNo             smallint          NOT NULL CONSTRAINT CK_DepreciationSchedule_MonthNo CHECK (MonthNo > 0),
    PlanVersion         int               NOT NULL CONSTRAINT CK_DepreciationSchedule_Version CHECK (PlanVersion > 0),
    IsCurrent           bit               NOT NULL,
    OpeningNet          decimal(19,4)     NOT NULL,
    Amount              decimal(19,4)     NOT NULL CONSTRAINT CK_DepreciationSchedule_Amount CHECK (Amount >= 0),
    ClosingNet          decimal(19,4)     NOT NULL,
    -- 1 Liniar · 2 Degresiv · 3 Primul an (accelerat) · 4 Fara faza (DepreciationPhase).
    MethodPhase         tinyint           NOT NULL CONSTRAINT CK_DepreciationSchedule_Phase CHECK (MethodPhase BETWEEN 1 AND 4),
    IsSuspended         bit               NOT NULL CONSTRAINT DF_DepreciationSchedule_Suspended DEFAULT (0),
    -- Pe unitati produse: unitatile lunii din care s-a calculat cota (M3 3.3).
    Units               decimal(19,4)     NULL CONSTRAINT CK_DepreciationSchedule_Units CHECK (Units >= 0),
    SourceDocumentType  varchar(40)       NULL,
    SourceDocumentId    bigint            NULL,
    CreatedAt           datetime2(3)      NOT NULL CONSTRAINT DF_DepreciationSchedule_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy           int               NOT NULL,
    CONSTRAINT CK_DepreciationSchedule_Month CHECK (DAY(PeriodMonth) = 1),
    CONSTRAINT CK_DepreciationSchedule_Net CHECK (ClosingNet = OpeningNet - Amount),
    CONSTRAINT CK_DepreciationSchedule_Source CHECK ((SourceDocumentType IS NULL AND SourceDocumentId IS NULL)
        OR (SourceDocumentType IS NOT NULL AND SourceDocumentId IS NOT NULL))
);
CREATE UNIQUE INDEX UX_DepreciationSchedule_Book_Month ON fa.DepreciationSchedule (AssetBookId, PeriodMonth) WHERE IsCurrent = 1;
CREATE INDEX IX_DepreciationSchedule_Book_Version ON fa.DepreciationSchedule (AssetBookId, PlanVersion);
CREATE INDEX IX_DepreciationSchedule_Month ON fa.DepreciationSchedule (PeriodMonth, AssetBookId) INCLUDE (Amount, IsSuspended) WHERE IsCurrent = 1;
GO

-- Regimurile carora li se scrie o versiune noua a planului: lunile de la FromMonth inainte se inlocuiesc (SP-05).
CREATE TYPE fa.DepreciationPlanBookList AS TABLE (
    AssetBookId  bigint  NOT NULL PRIMARY KEY,
    FromMonth    date    NOT NULL
);
GO

-- Randurile versiunii noi (SP-05).
CREATE TYPE fa.DepreciationScheduleRowList AS TABLE (
    AssetBookId  bigint         NOT NULL,
    PeriodMonth  date           NOT NULL,
    MonthNo      smallint       NOT NULL,
    OpeningNet   decimal(19,4)  NOT NULL,
    Amount       decimal(19,4)  NOT NULL,
    ClosingNet   decimal(19,4)  NOT NULL,
    MethodPhase  tinyint        NOT NULL,
    IsSuspended  bit            NOT NULL,
    Units        decimal(19,4)  NULL,
    PRIMARY KEY (AssetBookId, PeriodMonth)
);
GO
