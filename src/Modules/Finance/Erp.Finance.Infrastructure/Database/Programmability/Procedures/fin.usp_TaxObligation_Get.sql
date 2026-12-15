CREATE OR ALTER PROCEDURE fin.usp_TaxObligation_Get
    @CompanyId  int,
    @Id         int
AS
BEGIN
    -- O obligatie de plata (C4 3.7) pentru propunerea de OP (F2, C4.2b): suma, scadenta, declaratia si numarul ei de inregistrare, OP-ul deja
    -- propus si tipul de operatiune bancara BANK-PLATA-BUGET.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT o.Id, o.ReturnId, o.BudgetKind, o.Amount, o.DueDate, o.PaidAmount, o.PaymentOrderId, r.FormCode, r.PeriodFrom, r.RegistrationNumber,
        (SELECT Id FROM fin.TreasuryOperationType WHERE Code = N'BANK-PLATA-BUGET') AS OperationTypeId
    FROM fin.TaxObligation AS o JOIN fin.TaxReturn AS r ON r.Id = o.ReturnId
    WHERE o.Id = @Id AND o.CompanyId = @CompanyId;
END;
