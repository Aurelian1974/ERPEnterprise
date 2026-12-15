CREATE OR ALTER PROCEDURE fin.usp_ExpenseReport_SetSettlement
    @Id             int,
    @CashDocumentId int
AS
BEGIN
    -- SP-25, exceptie: apelata dupa tranzitia decontului, care l-a filtrat pe firma, in aceeasi tranzactie.
    -- Dispozitia (ciorna) generata din decont pentru diferenta (F1 3.7 regula 4).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    UPDATE fin.ExpenseReport SET SettlementCashDocumentId = @CashDocumentId WHERE Id = @Id;
END;
