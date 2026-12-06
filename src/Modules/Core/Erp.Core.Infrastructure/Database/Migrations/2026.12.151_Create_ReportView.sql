-- Vizualizarile salvate ale motorului comun de rapoarte (02.01, 3.5; A4): filtrele, coloanele si sortarea unui raport, personale sau partajate pe rol.
-- ReportCode e de forma <modul>.<raport> (de exemplu inv.StockAtDate). IsDefault: cel mult o vizualizare implicita pe utilizator, firma si raport.
-- SharedWithRoleId: utilizatorii cu rolul respectiv in firma vad vizualizarea (doar citire); o modifica numai proprietarul.
CREATE TABLE core.ReportView (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ReportView PRIMARY KEY,
    CompanyId        int               NOT NULL CONSTRAINT FK_ReportView_Company REFERENCES core.Company (Id),
    OwnerUserId      int               NOT NULL CONSTRAINT FK_ReportView_Owner REFERENCES core.[User] (Id),
    ReportCode       varchar(80)       NOT NULL,
    [Name]           nvarchar(100)     NOT NULL,
    FiltersJson      nvarchar(max)     NULL,
    ColumnsJson      nvarchar(max)     NULL,
    SortJson         nvarchar(max)     NULL,
    SharedWithRoleId int               NULL CONSTRAINT FK_ReportView_Role REFERENCES core.Role (Id),
    IsDefault        bit               NOT NULL CONSTRAINT DF_ReportView_IsDefault DEFAULT (0),
    CreatedAt        datetime2(3)      NOT NULL CONSTRAINT DF_ReportView_CreatedAt DEFAULT (sysutcdatetime()),
    ModifiedAt       datetime2(3)      NULL,
    RowVersion       rowversion        NOT NULL,
    CONSTRAINT CK_ReportView_Json CHECK ((FiltersJson IS NULL OR ISJSON(FiltersJson) = 1) AND (ColumnsJson IS NULL OR ISJSON(ColumnsJson) = 1)
        AND (SortJson IS NULL OR ISJSON(SortJson) = 1))
);
CREATE UNIQUE INDEX UX_ReportView_Name ON core.ReportView (CompanyId, OwnerUserId, ReportCode, [Name]);
CREATE UNIQUE INDEX UX_ReportView_Default ON core.ReportView (CompanyId, OwnerUserId, ReportCode) WHERE IsDefault = 1;
CREATE INDEX IX_ReportView_Shared ON core.ReportView (SharedWithRoleId, ReportCode) WHERE SharedWithRoleId IS NOT NULL;
GO
