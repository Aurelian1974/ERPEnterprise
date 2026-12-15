CREATE OR ALTER PROCEDURE purch.usp_ReceiptReport_SetNumber
    @CompanyId int,
    @ReceiptId bigint,
    @Number    nvarchar(30)
AS
BEGIN
    -- Numarul PV-ului din seria PVR, alocat la validarea NIR-ului (02.04, A4 4.5 pasul 4), in tranzactia validarii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE purch.ReceiptReport SET Number = @Number, ModifiedAt = SYSUTCDATETIME() WHERE CompanyId = @CompanyId AND ReceiptId = @ReceiptId AND Number IS NULL;
END;
