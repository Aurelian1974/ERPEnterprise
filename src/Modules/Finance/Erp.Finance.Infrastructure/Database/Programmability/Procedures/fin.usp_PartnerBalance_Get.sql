CREATE OR ALTER PROCEDURE fin.usp_PartnerBalance_Get
    @CompanyId int,
    @PartnerId int,
    @Role      tinyint = NULL,
    @AsOf      date
AS
BEGIN
    -- Soldul unui partener la o data (02.02, F3 2 regula 1, 6, IPartnerBalanceQueries.GetBalanceAsync): suma resturilor de plata ale partidelor
    -- cu data documentului pana la @AsOf, refacute din alocarile de pana la acea data (cele desfacute dupa @AsOf inca numara). Pe rol si
    -- moneda: soldul, in lei (la cursul partidei), restanta (partidele de sensul rolului cu scadenta trecuta: debit la client, credit la
    -- furnizor), vechimea maxima in zile si platile nealocate (incasari, plati, plati prin angajat). La o factura in rate, restante sunt numai ratele cu
    -- scadenta trecuta, fiecare cu vechimea ei (R254).
    -- Cifrele (SP-29): Role 1 = client, 2 = furnizor; OpenItem.Kind 5 = plata, 10 = plata prin angajat; Allocation.Status 1 = activa.
    -- Pe partenerul efectiv (N5.6): partidele partenerului si ale celor unite in el (core.fn_PartnerMembers).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Suma x curs: operanzii adusi la decimal(19,2) si decimal(18,8), ca produsul sa ajunga intreg (10 zecimale) la core.fn_RoundMagnitude.

    WITH Rests AS (
        SELECT o.Id, o.Role, o.Kind, o.CurrencyCode, o.ExchangeRate, o.DueDate,
            o.Amount - ISNULL(d.Allocated, 0) + ISNULL(c.Allocated, 0) AS OpenAsOf
        FROM fin.OpenItem AS o
        OUTER APPLY (SELECT SUM(a.DebitAmount) AS Allocated FROM fin.Allocation AS a
                     WHERE a.DebitOpenItemId = o.Id AND a.AllocationDate <= @AsOf AND (a.Status = 1 OR CAST(a.UndoneAt AS date) > @AsOf)) AS d
        OUTER APPLY (SELECT SUM(a.CreditAmount) AS Allocated FROM fin.Allocation AS a
                     WHERE a.CreditOpenItemId = o.Id AND a.AllocationDate <= @AsOf AND (a.Status = 1 OR CAST(a.UndoneAt AS date) > @AsOf)) AS c
        WHERE o.CompanyId = @CompanyId AND o.PartnerId IN (SELECT PartnerId FROM core.fn_PartnerMembers(@PartnerId)) AND (@Role IS NULL OR o.Role = @Role) AND o.DocumentDate <= @AsOf),
    Items AS (
        SELECT r.Role, r.Kind, r.CurrencyCode, p.DueDate, p.Amount AS OpenAsOf, CAST(upTo.Amount - later.Amount AS decimal(19,2)) AS OpenRon
        FROM Rests AS r
        CROSS APPLY fin.fn_OpenItem_DueParts(r.Id, r.DueDate, r.OpenAsOf) AS p
        CROSS APPLY core.fn_RoundMagnitude(CAST(p.Later + p.Amount AS decimal(19,2)) * CAST(r.ExchangeRate AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS upTo
        CROSS APPLY core.fn_RoundMagnitude(CAST(p.Later AS decimal(19,2)) * CAST(r.ExchangeRate AS decimal(18,8)), @AmountDecimals, @RoundingMode) AS later)
    SELECT @CompanyId AS CompanyId, @PartnerId AS PartnerId, i.Role, i.CurrencyCode,
        SUM(i.OpenAsOf) AS Balance,
        SUM(i.OpenRon) AS BalanceRon,
        SUM(CASE WHEN i.DueDate < @AsOf AND ((i.Role = 1 AND i.OpenAsOf > 0) OR (i.Role = 2 AND i.OpenAsOf < 0)) THEN i.OpenRon ELSE 0 END)
            AS OverdueRon,
        ISNULL(MAX(CASE WHEN i.DueDate < @AsOf AND ((i.Role = 1 AND i.OpenAsOf > 0) OR (i.Role = 2 AND i.OpenAsOf < 0)) THEN DATEDIFF(day, i.DueDate, @AsOf) END), 0)
            AS MaxOverdueDays,
        SUM(CASE WHEN i.Kind IN (5, 10) THEN i.OpenRon ELSE 0 END) AS UnallocatedPaymentsRon
    FROM Items AS i
    GROUP BY i.Role, i.CurrencyCode
    ORDER BY i.Role, i.CurrencyCode;
END;
