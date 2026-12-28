CREATE OR ALTER PROCEDURE sales.usp_Quote_Counters
    @CompanyId int,
    @UserId    int,
    @Today     date
AS
BEGIN
    -- Contoarele din capul listei de oferte (V3 11, macheta v3-01; R258): cate oferte vizibile sunt in fiecare vedere si valoarea lor fara TVA, pe monede, din toate
    -- ofertele firmei, nu din primele aduse in ecran. Conditiile sunt cele ale vederilor din sales.usp_Quote_List.
    -- [View]: 1 de aprobat, 2 expira curand, 3 fara raspuns.
    -- Starea ofertei (SalesQuote.Status): 2 de aprobat, 6 trimisa. @Scope: 1 = utilizatorul vede toti clientii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));

    SELECT CAST(v.[View] AS tinyint) AS [View], q.CurrencyCode, COUNT(*) AS [Count], SUM(q.NetAmount) AS Amount
    FROM sales.SalesQuote AS q
    LEFT JOIN sales.fn_QuoteSigns(@CompanyId, @Today) AS sg ON sg.QuoteId = q.Id
    CROSS APPLY (VALUES
        (1, CASE WHEN q.[Status] = 2 THEN 1 ELSE 0 END),
        (2, CASE WHEN sg.ExpiringSoon = 1 THEN 1 ELSE 0 END),
        (3, CASE WHEN sg.Unanswered = 1 THEN 1 ELSE 0 END)) AS v([View], IsIn)
    WHERE q.CompanyId = @CompanyId AND q.[Status] IN (2, 6) AND v.IsIn = 1
      AND (@Scope = 1 OR q.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today)))
    GROUP BY v.[View], q.CurrencyCode
    ORDER BY v.[View], q.CurrencyCode;
END;
