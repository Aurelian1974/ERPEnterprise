CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Counters
    @CompanyId int,
    @Today     date
AS
BEGIN
    -- Contoarele din capul listei de comenzi si din „Receptii de azi” (02.04 A3 4.5, A4 4.1; R258): cate comenzi sunt in fiecare vedere si valoarea lor fara TVA, pe
    -- monede, din toate comenzile firmei. [View], cu numerele din purch.fn_PurchaseOrderViews: 1 de aprobat, 2 de trimis, 3 neconfirmate, 5 intarziate,
    -- 8 asteptate pana azi, 9 in lucru. Toate sase tin numai de comenzile in lucru, deci cele inchise nu se mai citesc.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT v.[View], o.CurrencyCode, COUNT(*) AS [Count], SUM(o.NetAmount) AS Amount
    FROM purch.fn_PurchaseOrderViews(@CompanyId, @Today) AS v
    JOIN purch.PurchaseOrder AS o ON o.Id = v.PurchaseOrderId
    WHERE o.CompanyId = @CompanyId AND v.[View] IN (1, 2, 3, 5, 8, 9)
    GROUP BY v.[View], o.CurrencyCode
    ORDER BY v.[View], o.CurrencyCode;
END;
