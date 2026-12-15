CREATE OR ALTER PROCEDURE purch.usp_EvaluationCriterionDef_Ensure
    @CompanyId int
AS
BEGIN
    -- Cele cinci criterii manuale livrate (02.04 A7 3.3), create o singura data, la prima deschidere a listei sau la prima evaluare a firmei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM purch.EvaluationCriterionDef WHERE CompanyId = @CompanyId)
        INSERT INTO purch.EvaluationCriterionDef (CompanyId, Code, Name, IsRequired, HasExpiry, SortOrder) VALUES
            (@CompanyId, 'CERTIFICATES', N'Certificări valabile (ISO 9001, siguranța alimentară etc.)', 1, 1, 1),
            (@CompanyId, 'COMMUNICATION', N'Comunicare și suport', 1, 0, 2),
            (@CompanyId, 'COMMERCIAL', N'Condiții comerciale', 1, 0, 3),
            (@CompanyId, 'FLEXIBILITY', N'Flexibilitate', 1, 0, 4),
            (@CompanyId, 'COMPLIANCE_DOCS', N'Documente de conformitate', 1, 0, 5);
END;
GO
