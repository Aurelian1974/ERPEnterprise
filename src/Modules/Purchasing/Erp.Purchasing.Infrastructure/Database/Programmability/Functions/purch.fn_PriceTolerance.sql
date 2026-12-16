CREATE OR ALTER FUNCTION purch.fn_PriceTolerance (@CompanyId int)
RETURNS TABLE
AS
RETURN
    -- Tolerantele de pret ale firmei (02.04 A1 3.7): procentul si suma in lei. Firma fara rand de setari le primeste pe cele implicite ale tabelului, aceleasi ca in
    -- usp_PurchaseSettings_Get. Folosita la salvarea, revizia (53204) si confirmarea (53211) comenzii.
    SELECT ISNULL(s.PriceVarianceTolerancePct, 0.5) AS Pct, ISNULL(s.PriceVarianceToleranceAmount, 10) AS Amount
    FROM (SELECT 1 AS One) AS x
    LEFT JOIN purch.PurchaseSettings AS s ON s.CompanyId = @CompanyId;
