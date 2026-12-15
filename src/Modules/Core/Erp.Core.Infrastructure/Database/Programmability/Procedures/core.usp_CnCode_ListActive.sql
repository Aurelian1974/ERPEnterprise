CREATE OR ALTER PROCEDURE core.usp_CnCode_ListActive
AS
BEGIN
    -- Randurile NC8 in vigoare, pentru compararea cu fisierul de import (02.04 A6 3.7 pasul 2).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT [Key], Code, Kind, ParentKey, DashLevel, SortOrder, NameRo, NameEn, SupplementaryUom
    FROM core.CnCode
    WHERE ValidTo IS NULL
    ORDER BY SortOrder;
END;
