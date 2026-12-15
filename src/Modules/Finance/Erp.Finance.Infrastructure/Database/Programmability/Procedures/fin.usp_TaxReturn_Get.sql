CREATE OR ALTER PROCEDURE fin.usp_TaxReturn_Get
    @CompanyId  int,
    @Id         int
AS
BEGIN
    -- O declaratie (machetele c4-01, c4-02): antetul (cu versiunea formularului si optiunea de rambursare, C4.3b; declaratia corectata, C4.2b),
    -- randurile (la rectificativa, cu valoarea din declaratia corectata), fisierele (fara continut), comparatia, liniile pe partener si obligatiile;
    -- la D394, seriile facturilor emise (C4.4b); la D406, ultima cerere de generare (C4.5b).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT r.Id, r.FormCode, f.Name AS FormName, r.PeriodFrom, r.PeriodTo, r.Kind, r.Status, r.NeedsReview, r.DueDate, r.CalculatedAt, r.CalculationHash, r.GeneratedAt,
        r.SubmittedAt, r.RegistrationNumber, r.AmountDue, r.AmountRefundable, r.PrecompletedAt, r.RowVersion,
        v.Version AS FormVersion, r.RefundRequested, r.CorrectsReturnId, c.RegistrationNumber AS CorrectsRegistrationNumber
    FROM fin.TaxReturn AS r JOIN fin.TaxForm AS f ON f.Code = r.FormCode LEFT JOIN fin.TaxFormVersion AS v ON v.Id = r.FormVersionId
    LEFT JOIN fin.TaxReturn AS c ON c.Id = r.CorrectsReturnId WHERE r.Id = @Id AND r.CompanyId = @CompanyId;

    DECLARE @Corrects int = (SELECT CorrectsReturnId FROM fin.TaxReturn WHERE Id = @Id AND CompanyId = @CompanyId);
    SELECT l.RowCode, l.ColumnCode, l.Label, l.IsManual, l.CalculatedValue, l.ManualValue, l.ManualReason,
        CASE WHEN @Corrects IS NOT NULL THEN ISNULL(ISNULL(o.ManualValue, o.CalculatedValue), 0) END AS OriginalValue
    FROM fin.TaxReturnLine AS l
    LEFT JOIN fin.TaxReturnLine AS o ON o.ReturnId = @Corrects AND o.RowCode = l.RowCode AND o.ColumnCode = l.ColumnCode
    WHERE l.ReturnId = @Id ORDER BY l.SortOrder, l.RowCode, l.ColumnCode;

    SELECT Id, Kind, FileName, DATALENGTH(Content) AS Size, CreatedAt FROM fin.TaxReturnFile WHERE ReturnId = @Id ORDER BY Id;

    SELECT RowCode, ColumnCode, DeclaredValue, PrecompletedValue, IsOverThreshold, Explanation
    FROM fin.TaxReturnComparison WHERE ReturnId = @Id ORDER BY LEN(RowCode), RowCode, ColumnCode;

    SELECT Section, PartnerId, PartnerFiscalCode, PartnerCountryCode, PartnerName, VatRatePercent, Documents, BaseRon, VatRon, Issue, PartnerKind, CorrectionPeriod
    FROM fin.TaxReturnPartnerLine WHERE ReturnId = @Id ORDER BY Section, PartnerFiscalCode, VatRatePercent;

    SELECT Id, BudgetKind, Amount, DueDate, PaidAmount, PaidAt, PaymentOrderId FROM fin.TaxObligation WHERE ReturnId = @Id AND CompanyId = @CompanyId ORDER BY Id;

    SELECT Series, FirstNumber, LastNumber, Issued, Cancelled, CancelledNumbers, Missing, MissingNumbers
    FROM fin.TaxReturnInvoiceSeries WHERE ReturnId = @Id ORDER BY Series;

    -- Ultima cerere de generare in fundal (D406, C4.5b), cu progresul.
    SELECT TOP (1) Id, Status, Progress, Stage, Segments, Error, RequestedAt, FinishedAt
    FROM fin.TaxReturnGeneration WHERE ReturnId = @Id AND CompanyId = @CompanyId ORDER BY Id DESC;
END;
