CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_GetAgentUser
    @CompanyId int,
    @OrderId   bigint
AS
BEGIN
    -- Numarul comenzii si utilizatorul agentului ei (V3; notificarile din 02.01, 4.7). UserId e NULL pentru comanda fara agent sau cu agent extern fara cont.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT o.Number, a.UserId
    FROM sales.SalesOrder AS o
    LEFT JOIN sales.SalesAgent AS a ON a.Id = o.SalesAgentId
    WHERE o.Id = @OrderId AND o.CompanyId = @CompanyId;
END;
