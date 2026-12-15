CREATE OR ALTER PROCEDURE core.usp_EntityProperty_Get
    @EntityType varchar(20),
    @EntityId   bigint,
    @CompanyId  int
AS
BEGIN
    -- Proprietatile unei entitati din alt modul (02.01 3.2; prima: Asset, datele tehnice ale fisei M2): definitiile active valabile
    -- pentru firma, optiunile lor, utilizatorii activi (tipul 7) si valorile entitatii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id, d.Code, d.Name, d.DataType, d.AppliesTo, d.Section, d.SortOrder, d.IsRequired, d.IsFilterable
    FROM core.PropertyDefinition AS d
    WHERE d.EntityType = @EntityType AND d.IsActive = 1 AND (d.CompanyId IS NULL OR d.CompanyId = @CompanyId)
    ORDER BY d.Section, d.SortOrder, d.Name;

    SELECT o.Id, o.PropertyDefinitionId, o.Code, o.Label, o.IsActive
    FROM core.PropertyOption AS o
    JOIN core.PropertyDefinition AS d ON d.Id = o.PropertyDefinitionId
    WHERE d.EntityType = @EntityType AND d.IsActive = 1 AND (d.CompanyId IS NULL OR d.CompanyId = @CompanyId)
    ORDER BY o.PropertyDefinitionId, o.SortOrder, o.Label;

    SELECT Id, DisplayName FROM core.[User] WHERE IsActive = 1 ORDER BY DisplayName;

    SELECT v.PropertyDefinitionId, v.ValueText, v.ValueNumber, v.ValueDate, v.ValueBool, v.ValueOptionId, v.ValueUserId
    FROM core.PropertyValue AS v
    JOIN core.PropertyDefinition AS d ON d.Id = v.PropertyDefinitionId AND d.EntityType = @EntityType
    WHERE v.EntityId = @EntityId
    ORDER BY v.PropertyDefinitionId, v.Id;
END;
