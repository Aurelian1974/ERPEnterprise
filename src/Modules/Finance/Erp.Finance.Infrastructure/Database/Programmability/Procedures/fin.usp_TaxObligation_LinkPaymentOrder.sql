CREATE OR ALTER PROCEDURE fin.usp_TaxObligation_LinkPaymentOrder
    @CompanyId       int,
    @Id              int,
    @PaymentOrderId  int
AS
BEGIN
    -- OP-ul propus pentru o obligatie de plata (F2, C4.2b), retinut ca propunerea sa nu se repete.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    UPDATE fin.TaxObligation SET PaymentOrderId = @PaymentOrderId WHERE Id = @Id AND CompanyId = @CompanyId;
END;
