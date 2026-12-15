CREATE OR ALTER PROCEDURE fin.usp_TaxReturn_CarriedRefund
    @CompanyId  int,
    @Before     date
AS
BEGIN
    -- Soldul de rambursat reportat in D300 (C4 3.4, 4.1 pasul 1; C4.3b): suma negativa a ultimului D300 depus inaintea perioadei, daca pentru el
    -- nu s-a cerut rambursarea; altfel 0. Rectificativa depusa inlocuieste initiala (starea 5), deci conteaza ultima declaratie depusa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ISNULL((SELECT TOP (1) CASE WHEN RefundRequested = 1 THEN 0 ELSE AmountRefundable END
                   FROM fin.TaxReturn
                   WHERE CompanyId = @CompanyId AND FormCode = 'D300' AND Status = 4 AND PeriodTo < @Before
                   ORDER BY PeriodTo DESC, Kind DESC, Id DESC), 0) AS Carried;
END;
