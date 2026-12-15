CREATE OR ALTER PROCEDURE fa.usp_FixedAssetNomenclature_List
    @CompanyId int
AS
BEGIN
    -- Nomenclatoarele modulului (02.15 M1 3.8, 3.10; ecranul m1-06): motivele, modurile, starile, gestiunile firmei (M4.1b); formatele de eticheta;
    -- seriile firmei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Id, 'REASON' AS Kind, Code, Name, Kind AS ReasonKind, CAST(NULL AS varchar(60)) AS IntakeBehavior, RequiresAttachment AS Flag, IsSystem,
           IsActive, RowVersion
    FROM fa.AssetReason
    UNION ALL
    SELECT Id, 'MODE', Code, Name, NULL, IntakeBehavior, CAST(0 AS bit), IsSystem, IsActive, RowVersion
    FROM fa.AcquisitionMode
    UNION ALL
    SELECT Id, 'CONDITION', Code, Name, NULL, NULL, SuggestsImpairment, IsSystem, IsActive, RowVersion
    FROM fa.AssetCondition
    UNION ALL
    SELECT Id, 'CUSTODY', Code, Name, NULL, NULL, CAST(0 AS bit), CAST(0 AS bit), IsActive, RowVersion
    FROM fa.AssetCustody
    WHERE CompanyId = @CompanyId
    ORDER BY Kind, ReasonKind, Code;

    SELECT Id, Code, Name, Symbology, WidthMm, HeightMm, Fields, Material, IsSystem, IsActive, RowVersion
    FROM fa.LabelFormat
    ORDER BY Code;

    SELECT Id, Kind, Prefix, NextNumber, Padding, IsDefault, IsActive, RowVersion
    FROM fa.InventoryNumberSeries
    WHERE CompanyId = @CompanyId
    ORDER BY Kind, Prefix;
END;
