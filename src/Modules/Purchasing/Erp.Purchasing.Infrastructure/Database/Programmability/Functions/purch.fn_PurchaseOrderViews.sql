CREATE OR ALTER FUNCTION purch.fn_PurchaseOrderViews
(
    @CompanyId int,
    @Today     date
)
RETURNS TABLE
AS
RETURN
    -- Vederile listei de comenzi (02.04 A3 4.5; R258): un rand pentru fiecare vedere in care intra comanda, deci registrul filtreaza dupa [View], iar contoarele
    -- grupeaza dupa el si numara exact ce arata vederea.
    -- Fiecare vedere e o ramura cu starea ei scrisa direct, nu un CASE peste toate comenzile: la [View] cunoscut (RECOMPILE, SP-11) celelalte ramuri cad din plan,
    -- iar primitul, facturatul si data asteptata se calculeaza numai la vederile care le cer (4, 5, 6, 8).
    -- [View]: 1 de aprobat, 2 de trimis, 3 neconfirmate, 4 de primit saptamana aceasta, 5 intarziate, 6 primite nefacturate, 7 toate, 8 asteptate pana azi (cu
    -- cele intarziate), 9 in lucru (nici ciorne, nici inchise, nici anulate).
    -- Starea comenzii (PurchaseOrder.Status): 1 ciorna, 2 de aprobat, 3 confirmata, 4 inchisa, 5 aprobata, 6 trimisa, 9 anulata.
    SELECT CAST(v.[View] AS tinyint) AS [View], v.PurchaseOrderId
    FROM (SELECT 1 AS [View], o.Id AS PurchaseOrderId FROM purch.PurchaseOrder AS o WHERE o.CompanyId = @CompanyId AND o.[Status] = 2
          UNION ALL SELECT 2, o.Id FROM purch.PurchaseOrder AS o WHERE o.CompanyId = @CompanyId AND o.[Status] = 5
          UNION ALL SELECT 3, o.Id FROM purch.PurchaseOrder AS o WHERE o.CompanyId = @CompanyId AND o.[Status] = 6 AND o.ConfirmationRequired = 1
          UNION ALL SELECT 4, r.Id FROM purch.fn_PurchaseOrderRows(@CompanyId, @Today) AS r
                    WHERE r.[Status] IN (3, 6) AND r.NextExpectedDate BETWEEN @Today AND DATEADD(DAY, 7, @Today)
          UNION ALL SELECT 5, r.Id FROM purch.fn_PurchaseOrderRows(@CompanyId, @Today) AS r WHERE r.[Status] IN (3, 6) AND r.NextExpectedDate < @Today
          UNION ALL SELECT 6, r.Id FROM purch.fn_PurchaseOrderRows(@CompanyId, @Today) AS r WHERE r.[Status] IN (3, 4) AND r.ReceivedBase > r.InvoicedBase
          UNION ALL SELECT 7, o.Id FROM purch.PurchaseOrder AS o WHERE o.CompanyId = @CompanyId
          UNION ALL SELECT 8, r.Id FROM purch.fn_PurchaseOrderRows(@CompanyId, @Today) AS r WHERE r.[Status] IN (3, 6) AND r.NextExpectedDate <= @Today
          UNION ALL SELECT 9, o.Id FROM purch.PurchaseOrder AS o WHERE o.CompanyId = @CompanyId AND o.[Status] IN (2, 3, 5, 6)) AS v;
