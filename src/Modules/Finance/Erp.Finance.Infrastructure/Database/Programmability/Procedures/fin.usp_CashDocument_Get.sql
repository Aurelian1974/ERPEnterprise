CREATE OR ALTER PROCEDURE fin.usp_CashDocument_Get
    @CompanyId      int,
    @CashDocumentId int
AS
BEGIN
    -- Documentul de casa cu liniile lui (macheta f1-03) si datele necesare validarii: casa (serii, punct de lucru), tipul partenerului
    -- (plafoane PJ / PF; al celui efectiv, ca in fin.usp_CashLimit_GetDayTotals, SP-24: ciorna poate fi inca pe cel unit) si, pe linii, sensul si categoria de plafon a tipului de operatiune.
    -- InvoiceText = referinta liniei aratata omului: numerele facturilor in locul lui „OI:<id>” (fin.fn_OpenItem_RefText).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id, d.CompanyId, d.TreasuryAccountId, a.Code AS TreasuryAccountCode, a.Name AS TreasuryAccountName, a.BranchId, a.ReceiptSeriesId,
           a.CashInSeriesId, a.CashOutSeriesId, d.Kind, d.Number, d.DocumentDate, d.Status, d.PartnerId, p.Name AS PartnerName,
           COALESCE(ep.PartnerType, p.PartnerType) AS PartnerType, d.EmployeeId, CONCAT(e.LastName, N' ', e.FirstName) AS EmployeeName, d.PersonName,
           CAST(CASE WHEN d.PersonIdEncrypted IS NULL THEN 0 ELSE 1 END AS bit) AS HasPersonId, d.CurrencyCode, d.ExchangeRate, d.RateDate,
           d.TotalAmount, d.TotalAmountRon, d.Description, d.ReversalOfId, r.Number AS ReversalOfNumber, d.ReversedById, rb.Number AS ReversedByNumber,
           d.CashAdvanceId, ad.Purpose AS AdvancePurpose, ad.SettlementDueDate AS AdvanceDueDate, d.ExpenseReportId, d.ValidatedAt, v.DisplayName AS ValidatedByName, d.CreatedAt, d.ModifiedAt, m.DisplayName AS ModifiedByName, d.RowVersion
    FROM fin.CashDocument AS d
    JOIN fin.TreasuryAccount AS a ON a.Id = d.TreasuryAccountId
    LEFT JOIN core.Partner AS p ON p.Id = d.PartnerId
    LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = d.PartnerId
    LEFT JOIN core.Partner AS ep ON ep.Id = pe.EffectivePartnerId
    LEFT JOIN core.Employee AS e ON e.Id = d.EmployeeId
    LEFT JOIN fin.CashDocument AS r ON r.Id = d.ReversalOfId
    LEFT JOIN fin.CashDocument AS rb ON rb.Id = d.ReversedById
    LEFT JOIN fin.CashAdvance AS ad ON ad.Id = d.CashAdvanceId
    LEFT JOIN core.[User] AS v ON v.Id = d.ValidatedBy
    LEFT JOIN core.[User] AS m ON m.Id = ISNULL(d.ModifiedBy, d.CreatedBy)
    WHERE d.Id = @CashDocumentId AND d.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.TreasuryOperationTypeId, t.Code AS OperationTypeCode, t.Name AS OperationTypeName, t.Direction,
           t.CashLimitCategory, l.Amount, l.AmountRon, l.CounterTreasuryAccountId, ca.Code AS CounterTreasuryAccountCode, l.SettlementRef,
           l.CostCenterId, l.ProjectId, l.Note, l.GlAccountCode, t.CounterGlAccountCode AS OperationCounterGlAccountCode, n.InvoiceText
    FROM fin.CashDocumentLine AS l
    JOIN fin.CashDocument AS d ON d.Id = l.CashDocumentId
    JOIN fin.TreasuryOperationType AS t ON t.Id = l.TreasuryOperationTypeId
    LEFT JOIN fin.TreasuryAccount AS ca ON ca.Id = l.CounterTreasuryAccountId
    CROSS APPLY fin.fn_OpenItem_RefText(@CompanyId, l.SettlementRef) AS n
    WHERE l.CashDocumentId = @CashDocumentId AND d.CompanyId = @CompanyId
    ORDER BY l.LineNumber;
END;
