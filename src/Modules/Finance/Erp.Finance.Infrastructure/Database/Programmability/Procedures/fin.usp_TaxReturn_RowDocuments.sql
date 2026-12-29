CREATE OR ALTER PROCEDURE fin.usp_TaxReturn_RowDocuments
    @CompanyId  int,
    @ReturnId   int,
    @RowCode    varchar(30)
AS
BEGIN
    -- Documentele unui rand al decontului de TVA (C4.7b): randul intern (tipul de operatiune) sau randul formularului din maparea versiunii
    -- declaratiei (fin.TaxFormRowMapping; randurile comparate cu P300 vin ca R9), din registrul de TVA exigibil in perioada, pe document si nota, cu baza
    -- si TVA-ul, in ordinea descrescatoare a valorii (cele mai mari explica intai diferentele). Cel mult 500 de documente. Declaratia vamala scutita si fara taxe
    -- nu are nota (R211): EntryId, EntryNumber si JournalCode sunt NULL.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @From date, @To date, @VersionId int;
    SELECT @From = PeriodFrom, @To = PeriodTo, @VersionId = FormVersionId FROM fin.TaxReturn WHERE Id = @ReturnId AND CompanyId = @CompanyId;
    IF @From IS NULL
        THROW 51941, N'Declarația nu există.', 1;
    SELECT TOP (500) v.EntryId, e.Number AS EntryNumber, j.Code AS JournalCode, v.SourceDocumentType, v.DocumentNumber, v.DocumentDate, v.PartnerName,
        v.PartnerFiscalCode, v.OperationTypeCode, SUM(v.BaseRon) AS BaseRon, SUM(v.VatRon) AS VatRon
    FROM fin.VatEntry AS v
    LEFT JOIN fin.JournalEntry AS e ON e.Id = v.EntryId
    LEFT JOIN fin.Journal AS j ON j.Id = e.JournalId
    WHERE v.CompanyId = @CompanyId AND v.ExigibilityDate BETWEEN @From AND @To
      AND (v.OperationTypeCode = @RowCode
           OR v.OperationTypeCode IN (SELECT m.OperationTypeCode FROM fin.TaxFormRowMapping AS m WHERE m.FormVersionId = @VersionId AND (m.RowCode = @RowCode OR 'R' + m.RowCode = @RowCode)))
    GROUP BY v.EntryId, e.Number, j.Code, v.SourceDocumentType, v.DocumentNumber, v.DocumentDate, v.PartnerName, v.PartnerFiscalCode, v.OperationTypeCode
    ORDER BY ABS(SUM(v.BaseRon)) + ABS(SUM(v.VatRon)) DESC, v.DocumentDate, v.DocumentNumber;
END;
