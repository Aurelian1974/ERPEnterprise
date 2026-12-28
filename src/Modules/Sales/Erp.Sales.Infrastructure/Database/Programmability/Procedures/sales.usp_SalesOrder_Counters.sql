CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_Counters
    @CompanyId int,
    @UserId    int,
    @Today     date
AS
BEGIN
    -- Contoarele din capul listei de comenzi (V3 11, macheta v3-04; R258): cate comenzi vizibile sunt in fiecare vedere si valoarea lor fara TVA, pe monede, din
    -- toate comenzile firmei, nu din primele aduse in ecran. Conditiile sunt cele ale vederilor din sales.usp_SalesOrder_List.
    -- [View]: 1 deschise, 2 in risc, 3 intarziate, 4 ciorne, 5 de aprobat, 6 oprite (credit, avans sau aprobare).
    -- Starea comenzii (SalesOrder.Status): 1 ciorna, 2 de aprobat, 3 confirmata. @Scope: 1 = utilizatorul vede toti clientii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));

    SELECT CAST(v.[View] AS tinyint) AS [View], o.CurrencyCode, COUNT(*) AS [Count], SUM(o.NetAmount) AS Amount
    FROM sales.SalesOrder AS o
    LEFT JOIN sales.fn_SalesOrderSigns(@CompanyId, @Today) AS sg ON sg.SalesOrderId = o.Id
    CROSS APPLY (VALUES
        (1, CASE WHEN o.[Status] = 3 THEN 1 ELSE 0 END),
        (2, CASE WHEN o.[Status] = 3 AND sg.AtRisk = 1 THEN 1 ELSE 0 END),
        (3, CASE WHEN o.[Status] = 3 AND sg.IsLate = 1 THEN 1 ELSE 0 END),
        (4, CASE WHEN o.[Status] = 1 THEN 1 ELSE 0 END),
        (5, CASE WHEN o.[Status] = 2 THEN 1 ELSE 0 END),
        (6, CASE WHEN o.[Status] = 3 AND (o.CreditHold = 1 OR o.AdvanceHold = 1 OR o.ApprovalHold = 1) THEN 1 ELSE 0 END)) AS v([View], IsIn)
    WHERE o.CompanyId = @CompanyId AND o.[Status] IN (1, 2, 3) AND v.IsIn = 1
      AND (@Scope = 1 OR o.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today)))
    GROUP BY v.[View], o.CurrencyCode
    ORDER BY v.[View], o.CurrencyCode;
END;
