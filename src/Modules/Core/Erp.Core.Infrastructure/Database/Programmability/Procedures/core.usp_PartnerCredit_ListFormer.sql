CREATE OR ALTER PROCEDURE core.usp_PartnerCredit_ListFormer
    @CompanyId int
AS
BEGIN
    -- Limitele de credit completate pe fisa partenerului cat timp Nucleul avea limita lui (IFormerCreditLimits, R98). Nu se mai verifica si nu se mai
    -- scriu. Un partener unit apare la cel pastrat (SP-24), o singura data: intai limita lui proprie, altfel cea mai recenta.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH Limits AS (
        SELECT p.Id AS PartnerId, p.Code AS PartnerCode, p.Name AS PartnerName, p.FiscalCode, c.CreditLimit, c.OverLimitAction,
               ROW_NUMBER() OVER (PARTITION BY p.Id ORDER BY CASE WHEN c.PartnerId = p.Id THEN 0 ELSE 1 END, c.ModifiedAt DESC, c.PartnerId DESC) AS Rn
        FROM core.PartnerCredit AS c
        LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = c.PartnerId
        JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, c.PartnerId)
        WHERE c.CompanyId = @CompanyId AND c.CreditLimit IS NOT NULL AND p.IsCustomer = 1)
    SELECT PartnerId, PartnerCode, PartnerName, FiscalCode, CreditLimit, CAST(CASE WHEN OverLimitAction = 2 THEN 1 ELSE 0 END AS bit) AS BlocksOverLimit
    FROM Limits
    WHERE Rn = 1
    ORDER BY PartnerName, PartnerId;
END;
