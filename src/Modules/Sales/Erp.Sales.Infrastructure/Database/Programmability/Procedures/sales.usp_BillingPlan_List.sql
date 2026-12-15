CREATE OR ALTER PROCEDURE sales.usp_BillingPlan_List
    @CompanyId int,
    @Status    tinyint = NULL,
    @PartnerId int = NULL,
    @Search    nvarchar(100) = NULL,
    @OnDate    date = NULL
AS
BEGIN
    -- Planurile de facturare (02.03, V5 3.6): numarul, clientul, contractul, frecventa, perioada, data urmatoare, starea si valoarea unei perioade (liniile
    -- valabile la inceputul perioadei urmatoare). IndexationDue: planul activ indexat dupa IPC sau curs, cu aniversarea ajunsa la @OnDate
    -- (indicele sau cursul lipseste, ori urmatoarea factura il aplica). Cautarea dupa numar (fara majuscule exacte, SQL-24), client sau contract.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT b.Id, b.Number, b.PartnerId, p.Name AS PartnerName, b.ContractRef, b.CurrencyCode, b.Frequency, b.IntervalCount, b.StartDate, b.EndDate,
           b.NextBillingDate, b.[Status],
           CAST(ISNULL((SELECT SUM(ROUND(l.Qty * l.UnitPrice, 2)) FROM sales.BillingPlanLine AS l
                        WHERE l.PlanId = b.Id AND (l.ValidTo IS NULL OR l.ValidTo >= ISNULL(b.NextPeriodStart, b.StartDate))
                          AND (l.ValidFrom IS NULL OR l.ValidFrom <= ISNULL(b.NextPeriodStart, b.StartDate))), 0) AS decimal(19,4)) AS PeriodAmount,
           b.AutoValidate, b.Indexation, b.NextIndexationDate,
           CAST(CASE WHEN b.[Status] = 3 AND b.Indexation IN (2, 3) AND b.NextIndexationDate <= @OnDate THEN 1 ELSE 0 END AS bit) AS IndexationDue
    FROM sales.BillingPlan AS b
    JOIN core.Partner AS p ON p.Id = b.PartnerId
    WHERE b.CompanyId = @CompanyId AND (@Status IS NULL OR b.[Status] = @Status) AND (@PartnerId IS NULL OR b.PartnerId = @PartnerId)
      AND (@Search IS NULL OR b.NumberKey LIKE N'%' + UPPER(@Search) + N'%' OR p.Name LIKE N'%' + @Search + N'%' OR b.ContractRef LIKE N'%' + @Search + N'%')
    ORDER BY b.[Status], b.NextBillingDate, b.Id;
END;
