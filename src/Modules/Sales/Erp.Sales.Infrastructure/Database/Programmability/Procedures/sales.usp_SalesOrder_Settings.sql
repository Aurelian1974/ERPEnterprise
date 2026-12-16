CREATE OR ALTER PROCEDURE sales.usp_SalesOrder_Settings
    @CompanyId int,
    @PartnerId int = NULL,
    @OrderId   bigint = NULL
AS
BEGIN
    -- Setarile comenzilor ale firmei (V3 3.9, 3.12) si conditiile clientului care nu sunt in conditiile efective: prioritatea rezervarii, avansul cerut,
    -- referinta obligatorie (a firmei sau a clientului); V3.3: trimiterea confirmarii, proforma automata, avansul clientului nou (fara comenzi confirmate),
    -- importul si liniile de import nerezolvate ale comenzii date.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.ReserveOnConfirm, s.ReservationExpiryDays, s.ReservationHorizonDays, s.PromiseHorizonDays, s.PickLeadDays, s.PromiseMode,
           s.DuplicateCustomerRefAction,
           CAST(CASE WHEN s.RequiresCustomerOrderRef = 1 OR t.RequiresCustomerOrderRef = 1 THEN 1 ELSE 0 END AS bit) AS RequiresCustomerOrderRef,
           ISNULL(t.ReservationPriority, CAST(5 AS tinyint)) AS CustomerReservationPriority, t.RequiredAdvancePct AS CustomerRequiredAdvancePct,
           s.OrderConfirmationSendMode, s.AutoProformaOnAdvance, s.NewCustomerAdvancePct, s.ImportAutoConfirm, s.ImportPriceTolerancePct, s.ProformaDueDays,
           CAST(CASE WHEN @PartnerId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sales.SalesOrder AS o WHERE o.CompanyId = s.CompanyId AND o.PartnerId = @PartnerId
                     AND o.ConfirmedAt IS NOT NULL AND o.[Status] <> 9 AND (@OrderId IS NULL OR o.Id <> @OrderId)) THEN 1 ELSE 0 END AS bit) AS IsNewCustomer,
           (SELECT COUNT(*) FROM sales.SalesOrder AS o JOIN sales.SalesOrderImportLine AS il ON il.MessageId = o.ImportMessageId
            WHERE o.Id = @OrderId AND o.CompanyId = s.CompanyId AND il.MatchStatus IN (2, 3, 4)) AS UnresolvedImportLines
    FROM sales.SalesSettings AS s
    LEFT JOIN sales.CustomerTerms AS t ON t.CompanyId = s.CompanyId AND t.PartnerId = @PartnerId
    WHERE s.CompanyId = @CompanyId;
END;
