CREATE OR ALTER PROCEDURE purch.usp_PurchaseRequest_SetValue
    @CompanyId int,
    @Id        bigint,
    @Value     decimal(19,4)
AS
BEGIN
    -- Valoarea estimata a referatului dupa decizie sau retragere (02.04 A2 3.1), calculata de aplicatie din liniile ramase, cu rotunjirea firmei. Ruleaza in
    -- tranzactia deciziei, care tine antetul blocat. Intoarce versiunea noua.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE purch.PurchaseRequest SET EstimatedValueRon = @Value WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @@ROWCOUNT = 0
        THROW 53017, N'Referatul nu există.', 1;
    SELECT RowVersion FROM purch.PurchaseRequest WHERE Id = @Id AND CompanyId = @CompanyId;
END;
