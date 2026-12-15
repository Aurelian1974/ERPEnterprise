CREATE OR ALTER PROCEDURE purch.usp_Analysis_PaymentTerm
    @CompanyId int,
    @From      date,
    @To        date,
    @BuyerId   int = NULL
AS
BEGIN
    -- Termenul mediu de plata pe furnizor (02.04 A7 3.7): facturile si avansurile validate din perioada (data documentului), fara stornarile interne.
    -- ContractualDays = zilele pana la scadente (media ponderata cu sumele scadentelor), apoi ponderata cu valoarea facturii in lei; ActualDays = zilele pana la
    -- achitare (PaidAt, din FacturaAchitata), ponderate cu valoarea, doar pe facturile achitate. TermsDays = termenul din conditiile furnizorului (A1).
    -- @BuyerId: doar furnizorii atribuiti achizitorului (BuyerDataScope).
    -- Pe furnizorul efectiv (N5.7): facturile celor unite se aduna la furnizorul pastrat (core.v_PartnerEffective).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    WITH inv AS (
        SELECT COALESCE(pe.EffectivePartnerId, i.PartnerId) AS PartnerId, i.DocumentDate, i.TotalAmountRon, i.PaidAt, dd.DueDays
        FROM purch.SupplierInvoice AS i
        LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = i.PartnerId
        OUTER APPLY (SELECT SUM(CONVERT(decimal(19,4), d.Days) * d.Amount) / NULLIF(SUM(d.Amount), 0) AS DueDays
                     FROM (SELECT DATEDIFF(day, i.DocumentDate, s.DueDate) AS Days, s.Amount FROM purch.SupplierInvoiceSchedule AS s WHERE s.InvoiceId = i.Id) AS d) AS dd
        WHERE i.CompanyId = @CompanyId AND i.DocKind IN (1, 2) AND i.[Status] = 3 AND i.IsInternalReversal = 0 AND i.TotalAmountRon > 0
          AND i.DocumentDate BETWEEN @From AND @To
          AND (@BuyerId IS NULL OR EXISTS (SELECT 1 FROM purch.BuyerAssignment AS b WHERE b.CompanyId = @CompanyId AND b.UserId = @BuyerId AND b.PartnerId = i.PartnerId))
    )
    SELECT x.PartnerId, MAX(p.Name) AS PartnerName, MAX(t.PaymentTermDays) AS TermsDays, COUNT(*) AS Invoices, SUM(x.TotalAmountRon) AS InvoicedRon,
           SUM(x.DueDays * x.TotalAmountRon) / NULLIF(SUM(CASE WHEN x.DueDays IS NOT NULL THEN x.TotalAmountRon END), 0) AS ContractualDays,
           SUM(CASE WHEN x.PaidAt IS NOT NULL THEN 1 ELSE 0 END) AS PaidInvoices,
           SUM(CASE WHEN x.PaidAt IS NOT NULL THEN CONVERT(decimal(19,4), DATEDIFF(day, x.DocumentDate, x.PaidAt)) * x.TotalAmountRon END)
               / NULLIF(SUM(CASE WHEN x.PaidAt IS NOT NULL THEN x.TotalAmountRon END), 0) AS ActualDays
    FROM inv AS x
    JOIN core.Partner AS p ON p.Id = x.PartnerId
    LEFT JOIN purch.SupplierTerms AS t ON t.CompanyId = @CompanyId AND t.PartnerId = x.PartnerId
    GROUP BY x.PartnerId
    ORDER BY InvoicedRon DESC;
END;
GO
