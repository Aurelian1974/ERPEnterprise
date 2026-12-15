CREATE OR ALTER PROCEDURE purch.usp_CustomsDeclaration_IsConsumed
    @Id bigint
AS
BEGIN
    -- SP-25, exceptie: apelata dupa citirea DVI-ului pe firma curenta.
    -- Taxele DVI-ului au intrat in costul unui NIR validat (02.04 A6 4.7, 53661).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT CAST(CASE WHEN EXISTS (
        SELECT 1 FROM purch.LandedCostConsumption AS c
        JOIN purch.ImportCustomsDeclarationLine AS l ON l.Id = c.SourceLineId AND c.SourceType = 'CustomsDeclarationLine'
        JOIN purch.GoodsReceipt AS r ON r.Id = c.ReceiptId AND r.[Status] = 3
        WHERE l.DeclarationId = @Id) THEN 1 ELSE 0 END AS bit);
END;
