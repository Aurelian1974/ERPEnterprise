CREATE OR ALTER PROCEDURE fin.usp_PaymentOrder_Counters
    @CompanyId         int,
    @TreasuryAccountId int = NULL
AS
BEGIN
    -- Totalul neconfirmat din subsolul listei de ordine de plata (02.02 F2 4.2, macheta f2-03; R258): cate ordine neconfirmate are contul (NULL = toate conturile)
    -- si suma lor, pe monede, din toate ordinele, nu din cele cel mult 500 aduse in ecran. [View] = 4, neconfirmate (fin.fn_PaymentOrderViews).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT v.[View], o.CurrencyCode, COUNT(*) AS [Count], SUM(o.Amount) AS Amount
    FROM fin.PaymentOrder AS o
    JOIN fin.fn_PaymentOrderViews(@CompanyId) AS v ON v.PaymentOrderId = o.Id AND v.[View] = 4
    WHERE o.CompanyId = @CompanyId AND (@TreasuryAccountId IS NULL OR o.TreasuryAccountId = @TreasuryAccountId)
    GROUP BY v.[View], o.CurrencyCode
    ORDER BY o.CurrencyCode;
END;
