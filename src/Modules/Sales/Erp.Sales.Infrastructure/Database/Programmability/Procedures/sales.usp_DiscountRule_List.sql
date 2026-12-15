CREATE OR ALTER PROCEDURE sales.usp_DiscountRule_List
    @CompanyId int,
    @Search    nvarchar(50) = NULL,
    @Today     date
AS
BEGIN
    -- Regulile de discount ale firmei (V2 3.6, macheta v2-03): starea afisata e Expirata (4) dupa ValidTo; cautarea dupa cod (fara diferenta de majuscule).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Key nvarchar(51) = UPPER(LTRIM(RTRIM(ISNULL(@Search, N'')))) + N'%';
    SELECT r.Id, r.Code, r.Name, r.Kind, r.[Level], r.Calc, r.[Value], r.MaxValue, r.IsPromotion, r.Priority, r.ValidFrom, r.ValidTo,
           CAST(CASE WHEN r.[Status] = 2 AND r.ValidTo < @Today THEN 4 ELSE r.[Status] END AS tinyint) AS [Status],
           (SELECT COUNT(*) FROM sales.DiscountRuleTier AS t WHERE t.DiscountRuleId = r.Id) AS TierCount,
           (SELECT COUNT(*) FROM sales.DiscountRuleTarget AS t WHERE t.DiscountRuleId = r.Id) AS TargetCount
    FROM sales.DiscountRule AS r
    WHERE r.CompanyId = @CompanyId AND (@Key = N'%' OR r.CodeKey LIKE @Key)
    ORDER BY r.Priority, r.Code;
END;
