CREATE OR ALTER PROCEDURE fin.usp_OpenItem_ForPaymentOrders
    @CompanyId   int,
    @Ids         nvarchar(max),
    @ScheduleIds core.BigIdList READONLY,
    @DueUntil    date = NULL
AS
BEGIN
    -- Facturile de furnizor alese pentru ordine de plata (F2 „Din facturi scadente”, F3 macheta f3-04 „Creeaza OP-uri”): partida, partenerul,
    -- restul de plata (pozitiv), blocarile si litigiul, contul bancar activ al partenerului in moneda facturii (implicit intai) si cat din rest e deja pe
    -- ordine de plata in ciorna (R245).
    -- La o factura in rate (F3 3.1; R251), partea de plata e a ratelor alese (@ScheduleIds) sau, fara vreuna aleasa la ea, a celor scadente pana la @DueUntil
    -- (NULL = toate): DueAmount = suma lor, DueDrafted = cat din ea e pe ordine in ciorna, ChosenSchedules = cate dintre ratele alese mai sunt de plata.
    -- La o factura fara rate, partea de plata e tot restul. SupplierDocNo: numarul scris de furnizor pe factura, daca se stie.
    -- Furnizorul, profilul si contul bancar sunt ale partenerului efectiv (N5.6, SP-24): partida ramane pe cel unit, datele lui au trecut pe cel pastrat.
    -- Pana le trece consumatorul Finantelor, profilul celui unit se citeste din fin.fn_MergedPartnerProfile (R159).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Ce e pe ordinele in ciorna se strange o data: functiile trec prin toate ciornele firmei.
    CREATE TABLE #Items (OpenItemId bigint NOT NULL PRIMARY KEY, Amount decimal(19,2) NOT NULL);
    INSERT INTO #Items (OpenItemId, Amount)
    SELECT d.OpenItemId, SUM(d.Amount) FROM fin.fn_PaymentOrder_DraftedItems(@CompanyId) AS d GROUP BY d.OpenItemId;
    CREATE TABLE #Drafted (OpenItemId bigint NOT NULL, ScheduleId bigint NULL, Amount decimal(19,2) NOT NULL, INDEX IX_Drafted CLUSTERED (OpenItemId));
    INSERT INTO #Drafted (OpenItemId, ScheduleId, Amount)
    SELECT d.OpenItemId, d.ScheduleId, d.Amount FROM fin.fn_PaymentOrder_DraftedSchedules(@CompanyId, 0) AS d;

    SELECT o.Id AS OpenItemId, p.Id AS PartnerId, p.Name AS PartnerName, o.Role, o.Kind, o.DocumentNo, o.CurrencyCode, -o.OpenAmount AS OpenAmount, o.IsDisputed,
        o.IsBlockedForPayment, CAST(CASE WHEN pf.IsPaymentBlocked = 1 OR mp.IsPaymentBlocked = 1 THEN 1 ELSE 0 END AS bit) AS PartnerBlocked,
        (SELECT TOP (1) b.Id FROM core.PartnerBankAccount AS b WHERE b.PartnerId = p.Id AND b.IsActive = 1 AND b.Currency = o.CurrencyCode
         ORDER BY b.IsDefault DESC, b.Id) AS PartnerBankAccountId,
        ISNULL((SELECT d.Amount FROM #Items AS d WHERE d.OpenItemId = o.Id), 0) AS DraftedAmount,
        ISNULL(x.Amount, 0) AS DueAmount, ISNULL(x.Drafted, 0) AS DueDrafted, ISNULL(x.Chosen, 0) AS ChosenSchedules, o.SupplierDocNo
    FROM fin.OpenItem AS o
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, o.PartnerId)
    LEFT JOIN fin.PartnerFinanceProfile AS pf ON pf.CompanyId = o.CompanyId AND pf.PartnerId = p.Id AND pf.Role = o.Role
    LEFT JOIN fin.fn_MergedPartnerProfile(@CompanyId) AS mp ON mp.PartnerId = p.Id AND mp.Role = o.Role
    CROSS APPLY (SELECT COUNT(*) AS Schedules FROM fin.OpenItemSchedule AS s JOIN @ScheduleIds AS c ON c.Id = s.Id WHERE s.OpenItemId = o.Id) AS a
    CROSS APPLY (SELECT SUM(ABS(ISNULL(s.OpenAmount, i.OpenAmount))) AS Amount, SUM(ISNULL(d.Amount, 0)) AS Drafted, COUNT(c.Id) AS Chosen
                 FROM (VALUES (o.Id, o.OpenAmount)) AS i (Id, OpenAmount)
                 LEFT JOIN fin.OpenItemSchedule AS s ON s.OpenItemId = i.Id AND s.OpenAmount <> 0
                 LEFT JOIN @ScheduleIds AS c ON c.Id = s.Id
                 LEFT JOIN #Drafted AS d ON d.OpenItemId = i.Id AND (d.ScheduleId IS NULL OR d.ScheduleId = s.Id)
                 WHERE s.Id IS NULL OR c.Id IS NOT NULL OR (a.Schedules = 0 AND (@DueUntil IS NULL OR s.DueDate <= @DueUntil))) AS x
    WHERE o.CompanyId = @CompanyId AND o.Id IN (SELECT CAST(j.value AS bigint) FROM OPENJSON(@Ids) AS j)
    ORDER BY p.Name, o.DueDate, o.Id;
END;
