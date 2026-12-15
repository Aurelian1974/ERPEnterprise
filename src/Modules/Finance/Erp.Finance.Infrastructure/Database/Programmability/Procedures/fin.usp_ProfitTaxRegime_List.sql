CREATE OR ALTER PROCEDURE fin.usp_ProfitTaxRegime_List
    @CompanyId  int
AS
BEGIN
    -- Istoricul regimului impozitului pe profit al firmei (C4.6b): data de vigoare, regimul (1 profit, 2 microintreprindere), cota proprie
    -- (NULL = cota legala din fin.ProfitTaxRule), nota; cel mai recent intai.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT Id, ValidFrom, Regime, Rate, Note, RowVersion FROM fin.ProfitTaxRegime WHERE CompanyId = @CompanyId ORDER BY ValidFrom DESC;
END;
