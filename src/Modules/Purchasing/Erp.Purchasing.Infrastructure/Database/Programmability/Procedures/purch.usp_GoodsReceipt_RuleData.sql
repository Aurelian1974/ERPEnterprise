CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_RuleData
    @CompanyId int,
    @PartnerId int
AS
BEGIN
    -- Datele regulilor recepției (02.04, A4 3.6): setarile firmei si termenul minim ramas al furnizorului (suprascrie procentul firmei cand e completat). Firma fara rand de
    -- setari primeste valorile implicite.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ISNULL(s.BlindReceipt, 0) AS BlindReceipt, ISNULL(s.BlindRecountAllowed, 1) AS BlindRecountAllowed, ISNULL(s.ReceiptCommitteeMode, 1) AS ReceiptCommitteeMode,
           s.ReceiptCommitteeAboveRon, COALESCE(t.ReceiptMinShelfLifePct, s.ReceiptMinShelfLifePct, 0) AS ReceiptMinShelfLifePct
    FROM (SELECT 1 AS One) AS x
    LEFT JOIN purch.PurchaseSettings AS s ON s.CompanyId = @CompanyId
    LEFT JOIN purch.SupplierTerms AS t ON t.CompanyId = @CompanyId AND t.PartnerId = @PartnerId;
END;
