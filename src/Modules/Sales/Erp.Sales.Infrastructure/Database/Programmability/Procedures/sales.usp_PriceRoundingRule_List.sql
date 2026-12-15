CREATE OR ALTER PROCEDURE sales.usp_PriceRoundingRule_List
AS
BEGIN
    -- SP-25, exceptie: nomenclator al instalarii, comun firmelor; tabelele pe firma sunt citite numai pentru legaturi sau folosire in orice firma.
    -- Regulile de rotunjire (02.03, V2 3.2), nomenclator al instalarii. IsUsed: pe o lista sau pe o modificare de pret (codul nu se mai schimba).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.Code, r.Name, r.Step, r.Ending, r.Direction, r.IsSystem, r.IsActive,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM sales.PriceList AS l WHERE l.RoundingRuleId = r.Id)
                       OR EXISTS (SELECT 1 FROM sales.PriceChange AS c WHERE c.RoundingRuleId = r.Id) THEN 1 ELSE 0 END AS bit) AS IsUsed,
           r.RowVersion
    FROM sales.PriceRoundingRule AS r
    ORDER BY r.CodeKey;
END;
