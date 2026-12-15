CREATE OR ALTER PROCEDURE purch.usp_ReceiptSettings_Get
    @CompanyId int
AS
BEGIN
    -- Setarile recepției (02.04, A4 3.6) ale firmei; firma fara rand primeste valorile implicite, cu RowVersion zero. RowVersion e a randului de setari.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ISNULL(s.BlindReceipt, 0) AS BlindReceipt, ISNULL(s.BlindRecountAllowed, 1) AS BlindRecountAllowed, ISNULL(s.ReceiptCommitteeMode, 1) AS ReceiptCommitteeMode,
           s.ReceiptCommitteeAboveRon, ISNULL(s.ReceiptMinShelfLifePct, 0) AS ReceiptMinShelfLifePct, ISNULL(s.RowVersion, CAST(0 AS binary(8))) AS RowVersion
    FROM (SELECT 1 AS One) AS x
    LEFT JOIN purch.PurchaseSettings AS s ON s.CompanyId = @CompanyId;
END;
