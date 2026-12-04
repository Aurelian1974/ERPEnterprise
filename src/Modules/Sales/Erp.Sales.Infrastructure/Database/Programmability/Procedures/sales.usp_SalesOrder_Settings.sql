CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_Settings
    @CompanyId int,
    @PartnerId int = NULL
AS
BEGIN
    -- Setarile comenzilor ale firmei (V3 3.9, 3.12) si conditiile clientului care nu sunt in conditiile efective: prioritatea rezervarii, avansul cerut,
    -- referinta obligatorie (a firmei sau a clientului).
    SET NOCOUNT ON;

    SELECT s.ReserveOnConfirm, s.ReservationExpiryDays, s.ReservationHorizonDays, s.PromiseHorizonDays, s.PickLeadDays, s.PromiseMode,
           s.DuplicateCustomerRefAction,
           CAST(CASE WHEN s.RequiresCustomerOrderRef = 1 OR t.RequiresCustomerOrderRef = 1 THEN 1 ELSE 0 END AS bit) AS RequiresCustomerOrderRef,
           ISNULL(t.ReservationPriority, CAST(5 AS tinyint)) AS CustomerReservationPriority, t.RequiredAdvancePct AS CustomerRequiredAdvancePct
    FROM sales.SalesSettings AS s
    LEFT JOIN sales.CustomerTerms AS t ON t.CompanyId = s.CompanyId AND t.PartnerId = @PartnerId
    WHERE s.CompanyId = @CompanyId;
END;
