CREATE OR ALTER PROCEDURE fin.usp_ExpenseReport_Get
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- Decontul de cheltuieli (macheta f1-06): antetul cu avansul, aprobarea si dispozitia diferentei; liniile cu tipul de cheltuiala.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.EmployeeId, CONCAT(e.LastName, N' ', e.FirstName) AS EmployeeName, r.CashAdvanceId, a.Amount AS AdvanceGranted, a.Purpose AS AdvancePurpose,
           r.Number, r.DocumentDate, r.CurrencyCode, r.TotalJustified, r.AdvanceAmount, r.Difference, r.Description, r.Status, r.CreatedBy,
           c.DisplayName AS CreatedByName, r.CreatedAt, r.SubmittedAt, s.DisplayName AS SubmittedByName, r.ApprovedAt, ap.DisplayName AS ApprovedByName,
           r.ValidatedAt, r.SettlementCashDocumentId, sd.Number AS SettlementNumber, sd.Status AS SettlementStatus,
           r.ReturnedAt, rb.DisplayName AS ReturnedByName, r.ReturnReason, r.RowVersion
    FROM fin.ExpenseReport AS r
    JOIN core.Employee AS e ON e.Id = r.EmployeeId
    LEFT JOIN fin.CashAdvance AS a ON a.Id = r.CashAdvanceId
    LEFT JOIN core.[User] AS c ON c.Id = r.CreatedBy
    LEFT JOIN core.[User] AS s ON s.Id = r.SubmittedBy
    LEFT JOIN core.[User] AS ap ON ap.Id = r.ApprovedBy
    LEFT JOIN core.[User] AS rb ON rb.Id = r.ReturnedBy
    LEFT JOIN fin.CashDocument AS sd ON sd.Id = r.SettlementCashDocumentId
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.ExpenseTypeId, t.Code AS ExpenseTypeCode, t.Name AS ExpenseTypeName, t.IsPerDiem, l.JustificationKind, l.DocumentNo,
           l.DocumentDate, l.SupplierFiscalCode, l.SupplierInvoiceId, l.Amount, l.VatAmount, l.CostCenterId, l.ProjectId, l.Days, l.DailyAmount,
           l.NonTaxableAmount, l.TaxableAmount, l.Note, t.VatDeductionPercent, o.DocumentNo AS SupplierInvoiceNo, p.Name AS SupplierName,
           cc.Code + N' · ' + cc.Name AS CostCenterName, pr.Code + N' · ' + pr.Name AS ProjectName
    FROM fin.ExpenseReportLine AS l
    JOIN fin.ExpenseReport AS r ON r.Id = l.ExpenseReportId
    JOIN fin.ExpenseType AS t ON t.Id = l.ExpenseTypeId
    -- Factura aleasa pe linie, dupa partida ei (fara partida = nevalidata in Achizitii), cu partenerul efectiv (N5.6).
    LEFT JOIN fin.OpenItem AS o ON o.SourceDocumentType = 'Purchasing.SupplierInvoice' AND o.SourceDocumentId = l.SupplierInvoiceId
        AND o.SourceLineKey = N'' AND o.Role = 2 AND o.CompanyId = @CompanyId
    LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = o.PartnerId
    LEFT JOIN core.Partner AS p ON p.Id = COALESCE(pe.EffectivePartnerId, o.PartnerId)
    LEFT JOIN core.DimensionValue AS cc ON cc.Id = l.CostCenterId
    LEFT JOIN core.DimensionValue AS pr ON pr.Id = l.ProjectId
    WHERE l.ExpenseReportId = @Id AND r.CompanyId = @CompanyId
    ORDER BY l.LineNumber;
END;
