-- Data darii pe fiecare rand al preluarii initiale a obiectelor de inventar (02.15 M6.4, plan 5.1, cerere de client): fa.InUseIssueLine.PlacedOn (NULL =
-- data documentului), folosita de validare pentru pozitia creata (fa.InUseRecord.PlacedOn). Tipul liniilor primeste coloana; procedura de salvare se
-- recreeaza din Programmability.
ALTER TABLE fa.InUseIssueLine ADD PlacedOn date NULL;
GO

DROP PROCEDURE IF EXISTS fa.usp_InUseIssue_Save;
DROP TYPE fa.InUseIssueLineList;
GO

CREATE TYPE fa.InUseIssueLineList AS TABLE (
    LineNumber     smallint        NOT NULL PRIMARY KEY,
    SourceLineId   bigint          NULL,
    ItemId         int             NOT NULL,
    ItemVariantId  int             NULL,
    Quantity       decimal(19,6)   NOT NULL,
    UnitValue      decimal(19,6)   NOT NULL,
    Amount         decimal(19,2)   NOT NULL,
    EmployeeId     int             NULL,
    LocationId     int             NULL,
    CostCenterId   int             NULL,
    Notes          nvarchar(500)   NULL,
    PlacedOn       date            NULL
);
