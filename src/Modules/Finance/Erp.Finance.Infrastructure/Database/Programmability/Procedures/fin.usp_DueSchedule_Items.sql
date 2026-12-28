CREATE OR ALTER PROCEDURE fin.usp_DueSchedule_Items
    @CompanyId int,
    @Role      tinyint,
    @Day       date = NULL,
    @Before    date = NULL
AS
BEGIN
    -- Partidele scadente intr-o zi (@Day) sau restante (scadenta inainte de @Before), pe rol (F3 10, macheta f3-04, detaliul zilei): factura,
    -- partenerul, restul (al ratei, daca are rate) si observatiile: litigiu, blocare la plata (factura sau furnizor), e-Factura, partener
    -- inactiv la ANAF, contul bancar implicit al partenerului (pentru OP) si daca randul (factura sau rata, ScheduleId) e deja, intreg sau in parte, pe un
    -- ordin de plata in ciorna (R245, R251).
    -- Cifrele (SP-29): Role 1 = client, 2 = furnizor; OpenItem.Kind 1 = factura, 3 = factura de avans, 4 = nota de debit, 6 = sold initial;
    -- PartnerType 4 = persoana fizica; politica implicita: 2 zecimale, RoundingMode 1 = jumatatea departe de zero.
    -- Partenerul, profilul si contul bancar sunt ale partenerului efectiv (N5.6, SP-24): partida ramane pe cel unit, datele lui au trecut pe cel pastrat.
    -- Pana le trece consumatorul Finantelor, profilul celui unit se citeste din fin.fn_MergedPartnerProfile (R159).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Partile de pe ordinele in ciorna se strang o data: functia trece prin toate ciornele firmei.
    CREATE TABLE #Drafted (OpenItemId bigint NOT NULL, ScheduleId bigint NULL, INDEX IX_Drafted CLUSTERED (OpenItemId));
    INSERT INTO #Drafted (OpenItemId, ScheduleId)
    SELECT d.OpenItemId, d.ScheduleId FROM fin.fn_PaymentOrder_DraftedSchedules(@CompanyId, 0) AS d;
    -- Suma x curs: operanzii adusi la decimal(19,2) si decimal(18,8), ca produsul sa ajunga intreg (10 zecimale) la core.fn_RoundMagnitude.

    SELECT TOP (500) o.Id AS OpenItemId, s.Id AS ScheduleId, p.Id AS PartnerId, p.Name AS PartnerName, p.AnafInactive, o.DocumentNo, o.DocumentDate, ISNULL(s.DueDate, o.DueDate) AS DueDate,
        o.CurrencyCode, ABS(ISNULL(s.OpenAmount, o.OpenAmount)) AS OpenAmount, ABS((SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(CAST(ISNULL(s.OpenAmount, o.OpenAmount) AS decimal(19,2)) * CAST(o.ExchangeRate AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS rnd)) AS OpenRon,
        o.IsDisputed, o.IsBlockedForPayment, CAST(CASE WHEN pf.IsPaymentBlocked = 1 OR mp.IsPaymentBlocked = 1 THEN 1 ELSE 0 END AS bit) AS PartnerBlocked, o.EInvoiceStatus,
        CAST(CASE WHEN p.CountryCode <> 'RO' OR p.PartnerType = 4 THEN 1 ELSE 0 END AS bit) AS SpvExempt,
        (SELECT TOP (1) b.Id FROM core.PartnerBankAccount AS b WHERE b.PartnerId = p.Id AND b.IsActive = 1 AND b.Currency = o.CurrencyCode
         ORDER BY b.IsDefault DESC, b.Id) AS PartnerBankAccountId,
        CAST(CASE WHEN EXISTS (SELECT 1 FROM #Drafted AS d
                                WHERE d.OpenItemId = o.Id AND (d.ScheduleId IS NULL OR d.ScheduleId = s.Id)) THEN 1 ELSE 0 END AS bit) AS IsOnDraftOrder
    FROM fin.OpenItem AS o
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, o.PartnerId)
    LEFT JOIN fin.OpenItemSchedule AS s ON s.OpenItemId = o.Id AND s.OpenAmount <> 0
    LEFT JOIN fin.PartnerFinanceProfile AS pf ON pf.CompanyId = o.CompanyId AND pf.PartnerId = p.Id AND pf.Role = o.Role
    LEFT JOIN fin.fn_MergedPartnerProfile(@CompanyId) AS mp ON mp.PartnerId = p.Id AND mp.Role = o.Role
    WHERE o.CompanyId = @CompanyId AND o.Role = @Role AND o.OpenAmount <> 0 AND o.Kind IN (1, 3, 4, 6)
      AND ((o.Role = 1 AND o.Amount > 0) OR (o.Role = 2 AND o.Amount < 0))
      AND ((@Day IS NOT NULL AND ISNULL(s.DueDate, o.DueDate) = @Day) OR (@Before IS NOT NULL AND ISNULL(s.DueDate, o.DueDate) < @Before))
    ORDER BY ISNULL(s.DueDate, o.DueDate), p.Name, o.Id, s.Id;
END;
