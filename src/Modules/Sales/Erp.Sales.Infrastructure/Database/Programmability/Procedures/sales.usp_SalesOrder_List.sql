CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_List
    @CompanyId    int,
    @UserId       int,
    @Today        date,
    @Status       tinyint = NULL,
    @PartnerId    int = NULL,
    @SalesAgentId int = NULL,
    @Search       nvarchar(100) = NULL,
    @OnlyHolds    bit = 0,
    @Attention    tinyint = NULL
AS
BEGIN
    -- Lista comenzilor vizibile (V3 11, macheta v3-04): prima data promisa deschisa si daca restul stocabil e acoperit de livrarile din orizont;
    -- „doar oprite” = confirmate cu CreditHold, AdvanceHold sau ApprovalHold. Semnele livrarilor deschise (V3 11, V3.5): „in risc” = o livrare cu data de
    -- risc (acoperirea calculata azi e dupa data promisa); „intarziata” = o livrare cu data promisa (sau ceruta, fara promisiune) trecuta.
    -- @Attention: 1 doar cele in risc, 2 doar cele intarziate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    DECLARE @Like nvarchar(102) = N'%' + NULLIF(LTRIM(RTRIM(@Search)), N'') + N'%';

    SELECT TOP (1000) o.Id, o.Number, o.DocDate, o.PartnerId, p.Name AS PartnerName, o.SalesAgentId, a.Name AS SalesAgentName, o.CustomerOrderRef,
           o.CurrencyCode, o.NetAmount, o.TotalAmount, o.[Status], o.Revision, o.CreditHold, o.AdvanceHold, o.ApprovalHold,
           sg.FirstPromisedDate,
           CAST(CASE WHEN o.[Status] = 3 AND ISNULL(sg.OutsideHorizon, 0) = 0 THEN 1 ELSE 0 END AS bit) AS IsFullyReserved,
           tt.Code AS TransactionCode,
           CAST(ISNULL(sg.AtRisk, 0) AS bit) AS AtRisk,
           CAST(ISNULL(sg.IsLate, 0) AS bit) AS IsLate
    FROM sales.SalesOrder AS o
    JOIN core.Partner AS p ON p.Id = o.PartnerId
    JOIN core.TransactionType AS tt ON tt.Id = o.TransactionTypeId
    LEFT JOIN sales.SalesAgent AS a ON a.Id = o.SalesAgentId
    OUTER APPLY (
        SELECT MIN(x.PromisedDate) AS FirstPromisedDate,
               MAX(CASE WHEN x.IsInReservationHorizon = 0 THEN 1 ELSE 0 END) AS OutsideHorizon,
               MAX(CASE WHEN s.PromiseRiskDate IS NOT NULL THEN 1 ELSE 0 END) AS AtRisk,
               MAX(CASE WHEN ISNULL(x.PromisedDate, x.RequestedDate) < @Today THEN 1 ELSE 0 END) AS IsLate
        FROM sales.fn_SalesOrderOpenSchedule(@CompanyId) AS x
        JOIN sales.SalesOrderSchedule AS s ON s.Id = x.ScheduleId
        WHERE x.SalesOrderId = o.Id AND x.OpenQtyBase > 0
    ) AS sg
    WHERE o.CompanyId = @CompanyId
      AND (@Status IS NULL OR o.[Status] = @Status)
      AND (@PartnerId IS NULL OR o.PartnerId = @PartnerId)
      AND (@SalesAgentId IS NULL OR o.SalesAgentId = @SalesAgentId)
      AND (@Like IS NULL OR o.Number LIKE @Like OR p.Name LIKE @Like OR o.CustomerOrderRef LIKE @Like)
      AND (@Attention IS NULL OR (@Attention = 1 AND sg.AtRisk = 1) OR (@Attention = 2 AND sg.IsLate = 1))
      AND (@OnlyHolds = 0 OR (o.[Status] = 3 AND (o.CreditHold = 1 OR o.AdvanceHold = 1 OR o.ApprovalHold = 1)))
      AND (@Scope = 1 OR o.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today)))
    ORDER BY o.DocDate DESC, o.Id DESC;
END;
