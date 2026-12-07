-- 02.02 Contabilitate, C5.1b (RAMAS 1.36): coloanele configurabile ale rapoartelor definite. Fara coloane, raportul are perioada aleasa si pe cea
-- de comparatie (ca inainte). Tipul coloanei: 1 perioada aleasa, 2 perioada de comparatie (anul precedent), 3 o luna calendaristica din anul
-- datei de sfarsit (MonthNumber), 4 o valoare de dimensiune (CC centru de cost, PR proiect, cu codul ei), 5 o firma a grupului.
CREATE TABLE fin.ReportColumn (
    DefinitionId   int               NOT NULL CONSTRAINT FK_ReportColumn_Definition REFERENCES fin.ReportDefinition (Id),
    ColumnCode     varchar(30)       NOT NULL,
    Label          nvarchar(100)     NOT NULL,
    Kind           tinyint           NOT NULL,
    MonthNumber    tinyint           NULL,
    DimensionKind  char(2)           NULL,
    DimensionCode  nvarchar(30)      NULL,
    CompanyId      int               NULL CONSTRAINT FK_ReportColumn_Company REFERENCES core.Company (Id),
    SortOrder      int               NOT NULL,
    CONSTRAINT PK_ReportColumn PRIMARY KEY (DefinitionId, ColumnCode),
    CONSTRAINT CK_ReportColumn_Kind CHECK (Kind BETWEEN 1 AND 5),
    CONSTRAINT CK_ReportColumn_Month CHECK ((Kind = 3 AND MonthNumber BETWEEN 1 AND 12) OR (Kind <> 3 AND MonthNumber IS NULL)),
    CONSTRAINT CK_ReportColumn_Dimension CHECK ((Kind = 4 AND DimensionKind IN ('CC', 'PR') AND DimensionCode IS NOT NULL)
        OR (Kind <> 4 AND DimensionKind IS NULL AND DimensionCode IS NULL)),
    CONSTRAINT CK_ReportColumn_Company CHECK ((Kind = 5 AND CompanyId IS NOT NULL) OR (Kind <> 5 AND CompanyId IS NULL))
);

CREATE INDEX IX_ReportColumn_Company ON fin.ReportColumn (CompanyId) WHERE CompanyId IS NOT NULL;
