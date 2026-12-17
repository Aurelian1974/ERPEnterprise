CREATE OR ALTER PROCEDURE fin.usp_DueSchedule_Items
    @CompanyId int,
    @Role      tinyint,
    @Day       date = NULL,
    @Before    date = NULL
AS
BEGIN
    -- Partidele scadente intr-o zi (@Day) sau restante (scadenta inainte de @Before), pe rol (F3 10, macheta f3-04, detaliul zilei): factura,
    -- partenerul, restul (al ratei, daca are rate) si observatiile: litigiu, blocare la plata (factura sau furnizor), e-Factura, partener
    -- inactiv la ANAF, contul bancar implicit al partenerului (pentru OP).
    -- Partenerul, profilul si contul bancar sunt ale partenerului efectiv (N5.6, SP-24): partida ramane pe cel unit, datele lui au trecut pe cel pastrat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) o.Id AS OpenItemId, p.Id AS PartnerId, p.Name AS PartnerName, p.AnafInactive, o.DocumentNo, o.DocumentDate, ISNULL(s.DueDate, o.DueDate) AS DueDate,
        o.CurrencyCode, ABS(ISNULL(s.OpenAmount, o.OpenAmount)) AS OpenAmount, ABS(ROUND(ISNULL(s.OpenAmount, o.OpenAmount) * o.ExchangeRate, 2)) AS OpenRon,
        o.IsDisputed, o.IsBlockedForPayment, CAST(ISNULL(pf.IsPaymentBlocked, 0) AS bit) AS PartnerBlocked, o.EInvoiceStatus,
        CAST(CASE WHEN p.CountryCode <> 'RO' OR p.PartnerType = 4 THEN 1 ELSE 0 END AS bit) AS SpvExempt,
        (SELECT TOP (1) b.Id FROM core.PartnerBankAccount AS b WHERE b.PartnerId = p.Id AND b.IsActive = 1 AND b.Currency = o.CurrencyCode
         ORDER BY b.IsDefault DESC, b.Id) AS PartnerBankAccountId
    FROM fin.OpenItem AS o
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, o.PartnerId)
    LEFT JOIN fin.OpenItemSchedule AS s ON s.OpenItemId = o.Id AND s.OpenAmount <> 0
    LEFT JOIN fin.PartnerFinanceProfile AS pf ON pf.CompanyId = o.CompanyId AND pf.PartnerId = p.Id AND pf.Role = o.Role
    WHERE o.CompanyId = @CompanyId AND o.Role = @Role AND o.OpenAmount <> 0 AND o.Kind IN (1, 3, 4, 6)
      AND ((o.Role = 1 AND o.Amount > 0) OR (o.Role = 2 AND o.Amount < 0))
      AND ((@Day IS NOT NULL AND ISNULL(s.DueDate, o.DueDate) = @Day) OR (@Before IS NOT NULL AND ISNULL(s.DueDate, o.DueDate) < @Before))
    ORDER BY ISNULL(s.DueDate, o.DueDate), p.Name, o.Id;
END;
