CREATE OR ALTER PROCEDURE purch.usp_PurchaseNeed_List
    @CompanyId int,
    @Status    tinyint = NULL
AS
BEGIN
    -- Lista necesarelor (02.04 A2 11), cu numarul de linii si valoarea estimata in moneda liniilor (SP-11).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);
    -- Valoarea liniei (cantitate x pret / factor): inmultirea se face inaintea impartirii, cu operanzii adusi la decimal(17,6) x decimal(16,6), ca
    -- rezultatul sa ajunga la functia de rotunjire cu 10 zecimale, nu cu 6 (R112, G98); o valoare care nu incape in tipul ingust (TRY_CAST da NULL)
    -- se calculeaza ca inainte, fara eroarea 8115.

    SELECT TOP (200) n.Id, n.Number, n.DocDate, n.HorizonDate, n.CalculatedBy, n.[Status],
           (SELECT COUNT(*) FROM purch.PurchaseNeedLine AS l WHERE l.NeedId = n.Id) AS LineCount,
           ISNULL((SELECT SUM(v.Value) FROM purch.PurchaseNeedLine AS l
                   CROSS APPLY (SELECT CAST(rnd.Amount AS decimal(19,2)) AS Value FROM core.fn_RoundAmount(ISNULL(TRY_CAST(l.QtyBase AS decimal(17,6)) * TRY_CAST(ISNULL(l.UnitPrice, 0) AS decimal(16,6)) / l.UomFactor, l.QtyBase / l.UomFactor * ISNULL(l.UnitPrice, 0)), @AmountDecimals, @RoundingMode) AS rnd) AS v
                   WHERE l.NeedId = n.Id), 0) AS EstimatedValue
    FROM purch.PurchaseNeed AS n
    WHERE n.CompanyId = @CompanyId AND (@Status IS NULL OR n.[Status] = @Status)
    ORDER BY n.Id DESC;
END;
