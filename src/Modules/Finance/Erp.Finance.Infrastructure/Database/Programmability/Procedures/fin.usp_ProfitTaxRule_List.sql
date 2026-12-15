CREATE OR ALTER PROCEDURE fin.usp_ProfitTaxRule_List
    @At  date
AS
BEGIN
    -- Regulile impozitului pe profit in vigoare la o data (C4.6b): ultima versiune a fiecarui cod.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT r.Code, r.Value, r.ValidFrom, r.Description FROM fin.ProfitTaxRule AS r
    WHERE r.ValidFrom = (SELECT MAX(x.ValidFrom) FROM fin.ProfitTaxRule AS x WHERE x.Code = r.Code AND x.ValidFrom <= @At)
    ORDER BY r.Code;
END;
