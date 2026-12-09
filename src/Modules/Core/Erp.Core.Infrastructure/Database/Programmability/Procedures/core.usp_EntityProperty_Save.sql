CREATE OR ALTER PROCEDURE core.usp_EntityProperty_Save
    @EntityType varchar(20),
    @EntityId   bigint,
    @CompanyId  int,
    @Properties core.PropertyValueList READONLY,
    @UserId     int
AS
BEGIN
    -- Inlocuieste valorile proprietatilor unei entitati din alt modul (02.01 3.2), in tranzactia comenzii modulului; regulile de forma
    -- (tipul, obligatorii) sunt verificate inainte in aplicatie. Valorile proprietatilor dezactivate sau ale altei firme raman.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (
        SELECT 1
        FROM @Properties AS p
        LEFT JOIN core.PropertyDefinition AS d ON d.Id = p.PropertyDefinitionId AND d.EntityType = @EntityType AND d.IsActive = 1
            AND (d.CompanyId IS NULL OR d.CompanyId = @CompanyId)
        LEFT JOIN core.PropertyOption AS o ON o.Id = p.ValueOptionId AND o.PropertyDefinitionId = p.PropertyDefinitionId
        LEFT JOIN core.[User] AS u ON u.Id = p.ValueUserId
        WHERE d.Id IS NULL OR (p.ValueOptionId IS NOT NULL AND o.Id IS NULL) OR (p.ValueUserId IS NOT NULL AND u.Id IS NULL))
        THROW 50021, N'O proprietate sau o valoare aleasă nu există.', 1;

    DELETE v
    FROM core.PropertyValue AS v
    JOIN core.PropertyDefinition AS d ON d.Id = v.PropertyDefinitionId AND d.EntityType = @EntityType AND d.IsActive = 1
        AND (d.CompanyId IS NULL OR d.CompanyId = @CompanyId)
    WHERE v.EntityId = @EntityId;

    INSERT INTO core.PropertyValue (PropertyDefinitionId, EntityId, ValueText, ValueNumber, ValueDate, ValueBool, ValueOptionId, ValueUserId, CreatedBy)
    SELECT p.PropertyDefinitionId, @EntityId, p.ValueText, p.ValueNumber, p.ValueDate, p.ValueBool, p.ValueOptionId, p.ValueUserId, @UserId
    FROM @Properties AS p;
END;
