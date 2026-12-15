CREATE OR ALTER PROCEDURE fin.usp_TaxObligation_Refresh
    @Id  int
AS
BEGIN
    -- SP-25, exceptie: procedura interna, apelata din fin.usp_TaxObligation_Pay si fin.usp_TaxObligation_Unpay.
    -- Suma platita a unei obligatii din platile ei nestornate; stinsa (PaidAt = ultima plata) cand acopera suma, iar suma planificata in F5
    -- urmeaza starea (inactiva cand obligatia e stinsa). Apelata din usp_TaxObligation_Pay si _Unpay, in tranzactia lor.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Paid decimal(19,2), @Last date;
    SELECT @Paid = ISNULL(SUM(Amount), 0), @Last = MAX(PaymentDate) FROM fin.TaxObligationPayment WHERE ObligationId = @Id AND ReversedAt IS NULL;
    UPDATE fin.TaxObligation SET PaidAmount = @Paid, PaidAt = CASE WHEN @Paid >= Amount THEN @Last END WHERE Id = @Id;
    UPDATE p SET IsActive = CASE WHEN o.PaidAt IS NULL THEN 1 ELSE 0 END, ModifiedAt = SYSUTCDATETIME()
    FROM fin.CashFlowPlanItem AS p JOIN fin.TaxObligation AS o ON o.PlanItemId = p.Id
    WHERE o.Id = @Id AND p.IsActive <> CASE WHEN o.PaidAt IS NULL THEN 1 ELSE 0 END;
END;
