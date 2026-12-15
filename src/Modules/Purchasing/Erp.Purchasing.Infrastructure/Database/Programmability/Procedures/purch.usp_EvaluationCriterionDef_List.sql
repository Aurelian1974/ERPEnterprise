CREATE OR ALTER PROCEDURE purch.usp_EvaluationCriterionDef_List
    @CompanyId int
AS
BEGIN
    -- Criteriile manuale ale evaluarii (02.04 A7 3.3), active si inactive, in ordinea afisarii; UsedCount = in cate evaluari apare criteriul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id, d.Code, d.Name, d.IsRequired, d.HasExpiry, d.SortOrder, d.IsActive,
           (SELECT COUNT(*) FROM purch.SupplierEvaluationCriterion AS c WHERE c.CriterionId = d.Id) AS UsedCount
    FROM purch.EvaluationCriterionDef AS d
    WHERE d.CompanyId = @CompanyId
    ORDER BY d.SortOrder, d.Id;
END;
GO
