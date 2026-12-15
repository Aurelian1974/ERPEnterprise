CREATE OR ALTER PROCEDURE fin.usp_Account_SplitInfo
    @CompanyId int,
    @AccountId int,
    @SplitDate date
AS
BEGIN
    -- Datele asistentului „Imparte contul” (C1 3.4): contul de impartit (set 1: cod, nivel, activ, al firmei), analiticele lui directe cu
    -- starea la data impartirii (set 2) si soldul contului pana la data impartirii inclusiv, din notele validate si cele stornate, pe fiecare
    -- combinatie de dimensiuni si moneda (set 3): debit - credit in lei si suma in valuta cu semn (debit +, credit −). Din ziua analiticelor
    -- contul nu mai primeste note, deci in data impartirii intra doar nota de reclasificare: dupa validarea ei soldul e zero si o a doua
    -- impartire nu mai are ce muta.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT a.Id, a.Code, a.Level, a.IsActive, a.CompanyId, a.IsPostable
    FROM fin.GlAccount AS a
    WHERE a.Id = @AccountId AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId);

    SELECT k.Id, k.Code, k.IsActive, k.IsPostable, k.ValidFrom, k.ValidTo, k.CompanyId
    FROM fin.GlAccount AS k
    WHERE k.ParentId = @AccountId AND (k.CompanyId IS NULL OR k.CompanyId = @CompanyId)
    ORDER BY k.Code;

    SELECT l.PartnerId, l.EmployeeId, l.CostCenterId, l.ProjectId, l.WarehouseId, l.SiteId, l.CurrencyCode,
           SUM(l.DebitRon - l.CreditRon) AS NetRon,
           SUM(CASE WHEN l.CurrencyCode IS NULL THEN CAST(0 AS decimal(19, 2)) WHEN l.Side = 1 THEN l.AmountCurrency ELSE -l.AmountCurrency END) AS NetCurrency
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    WHERE e.CompanyId = @CompanyId AND l.AccountId = @AccountId AND e.Status >= 2 AND e.AccountingDate <= @SplitDate
    GROUP BY l.PartnerId, l.EmployeeId, l.CostCenterId, l.ProjectId, l.WarehouseId, l.SiteId, l.CurrencyCode
    HAVING SUM(l.DebitRon - l.CreditRon) <> 0
    ORDER BY l.PartnerId, l.EmployeeId, l.CostCenterId, l.ProjectId, l.WarehouseId, l.SiteId, l.CurrencyCode;
END;
