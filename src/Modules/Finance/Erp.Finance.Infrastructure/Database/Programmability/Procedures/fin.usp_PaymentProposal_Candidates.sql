CREATE OR ALTER PROCEDURE fin.usp_PaymentProposal_Candidates
    @CompanyId           int,
    @DueUntil            date,
    @PartnerIds          nvarchar(max) = NULL,
    @Currencies          nvarchar(max) = NULL,
    @MaxPriority         tinyint = NULL,
    @ExcludeProposalId   int = NULL,
    @ScheduleIds         core.BigIdList READONLY
AS
BEGIN
    -- Partidele de furnizor de propus la plata (F5 4.1 pasii 2–3): datoriile deschise scadente pana la @DueUntil, fara cele in litigiu, blocate
    -- la plata, ale furnizorilor blocati si cele aflate deja intr-o propunere activa (alta decat @ExcludeProposalId); restul pozitiv, prioritatea
    -- si contul preferat din profil, contul bancar al furnizorului in moneda facturii, inactivitatea ANAF si starea e-Factura. Ordinea: prioritate,
    -- scadenta (FIFO). Partea acoperita de OP-uri validate e deja scazuta din rest (F3); facturile de pe un OP in ciorna nu se propun (R245), fiindca
    -- la generare ar fi sarite.
    -- La o factura in rate (F3 3.1; R251) se propun numai ratele scadente pana la @DueUntil sau, daca vreuna e aleasa in @ScheduleIds, numai cele alese,
    -- fara cele atinse de un OP in ciorna: DueAmount = suma lor, DueDate = cea mai veche scadenta dintre ele. OpenAmount = restul facturii fara ce e pe
    -- ordine in ciorna, cel mult cat se poate propune.
    -- Cifrele (SP-29): Role 2 = furnizor; OpenItem.Kind 1 = factura, 4 = nota de debit, 6 = sold initial; PartnerType 4 = persoana
    -- fizica; prioritatea lipsa = 3.
    -- Furnizorul, profilul si contul bancar sunt ale partenerului efectiv (N5.6, SP-24): partida ramane pe cel unit, datele lui au trecut pe cel pastrat.
    -- Pana le trece consumatorul Finantelor, profilul celui unit se citeste din fin.fn_MergedPartnerProfile (R159).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Ce e pe ordinele in ciorna se strange o data: functiile trec prin toate ciornele firmei.
    CREATE TABLE #Items (OpenItemId bigint NOT NULL PRIMARY KEY, Amount decimal(19,2) NOT NULL);
    INSERT INTO #Items (OpenItemId, Amount)
    SELECT d.OpenItemId, SUM(d.Amount) FROM fin.fn_PaymentOrder_DraftedItems(@CompanyId) AS d GROUP BY d.OpenItemId;
    CREATE TABLE #Drafted (OpenItemId bigint NOT NULL, ScheduleId bigint NULL, INDEX IX_Drafted CLUSTERED (OpenItemId));
    INSERT INTO #Drafted (OpenItemId, ScheduleId)
    SELECT d.OpenItemId, d.ScheduleId FROM fin.fn_PaymentOrder_DraftedSchedules(@CompanyId, 0) AS d;

    SELECT o.Id AS OpenItemId, p.Id AS PartnerId, p.Name AS PartnerName, o.DocumentNo, x.DueDate, o.CurrencyCode,
        -o.OpenAmount - ISNULL((SELECT d.Amount FROM #Items AS d WHERE d.OpenItemId = o.Id), 0) AS OpenAmount, x.DueAmount, o.ExchangeRate,
        w.PaymentPriority, w.PreferredTreasuryAccountId, CAST(ISNULL(p.AnafInactive, 0) AS bit) AS AnafInactive, o.EInvoiceStatus,
        CAST(CASE WHEN p.CountryCode <> 'RO' OR p.PartnerType = 4 THEN 1 ELSE 0 END AS bit) AS SpvExempt,
        (SELECT TOP (1) b.Id FROM core.PartnerBankAccount AS b WHERE b.PartnerId = p.Id AND b.IsActive = 1 AND b.Currency = o.CurrencyCode
         ORDER BY b.IsDefault DESC, b.Id) AS PartnerBankAccountId
    FROM fin.OpenItem AS o
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, o.PartnerId)
    LEFT JOIN fin.PartnerFinanceProfile AS pf ON pf.CompanyId = o.CompanyId AND pf.PartnerId = p.Id AND pf.Role = o.Role
    LEFT JOIN fin.fn_MergedPartnerProfile(@CompanyId) AS mp ON mp.PartnerId = p.Id AND mp.Role = o.Role
    CROSS APPLY (SELECT ISNULL(CASE WHEN pf.Id IS NULL THEN mp.PaymentPriority ELSE pf.PaymentPriority END, 3) AS PaymentPriority,
                     CASE WHEN pf.Id IS NULL THEN mp.PreferredTreasuryAccountId ELSE pf.PreferredTreasuryAccountId END AS PreferredTreasuryAccountId) AS w
    CROSS APPLY (SELECT MIN(ISNULL(s.DueDate, i.DueDate)) AS DueDate, SUM(ABS(ISNULL(s.OpenAmount, i.OpenAmount))) AS DueAmount
                 FROM (VALUES (o.Id, o.OpenAmount, o.DueDate)) AS i (Id, OpenAmount, DueDate)
                 LEFT JOIN fin.OpenItemSchedule AS s ON s.OpenItemId = i.Id AND s.OpenAmount <> 0
                 WHERE (s.Id IS NULL OR s.Id IN (SELECT c.Id FROM @ScheduleIds AS c)
                        OR (s.DueDate <= @DueUntil
                            AND NOT EXISTS (SELECT 1 FROM @ScheduleIds AS c JOIN fin.OpenItemSchedule AS a ON a.Id = c.Id WHERE a.OpenItemId = i.Id)))
                   AND NOT EXISTS (SELECT 1 FROM #Drafted AS d
                                   WHERE d.OpenItemId = i.Id AND (d.ScheduleId IS NULL OR d.ScheduleId = s.Id))) AS x
    WHERE o.CompanyId = @CompanyId AND o.Role = 2 AND o.Amount < 0 AND o.OpenAmount < 0 AND o.Kind IN (1, 4, 6) AND o.DueDate <= @DueUntil
      AND o.IsDisputed = 0 AND o.IsBlockedForPayment = 0 AND ISNULL(pf.IsPaymentBlocked, 0) = 0 AND ISNULL(mp.IsPaymentBlocked, 0) = 0
      AND (@MaxPriority IS NULL OR w.PaymentPriority <= @MaxPriority)
      AND (@PartnerIds IS NULL OR p.Id IN (SELECT COALESCE(x.EffectivePartnerId, CAST(j.value AS int))
                                              FROM OPENJSON(@PartnerIds) AS j LEFT JOIN core.v_PartnerEffective AS x ON x.PartnerId = CAST(j.value AS int)))
      AND (@Currencies IS NULL OR o.CurrencyCode IN (SELECT CAST(j.value AS char(3)) FROM OPENJSON(@Currencies) AS j))
      AND NOT EXISTS (SELECT 1 FROM fin.PaymentProposalLine AS l
                      WHERE l.OpenItemId = o.Id AND l.IsActive = 1 AND (@ExcludeProposalId IS NULL OR l.PaymentProposalId <> @ExcludeProposalId))
      AND x.DueAmount > 0
    ORDER BY w.PaymentPriority, x.DueDate, o.DocumentDate, o.Id;
END;
