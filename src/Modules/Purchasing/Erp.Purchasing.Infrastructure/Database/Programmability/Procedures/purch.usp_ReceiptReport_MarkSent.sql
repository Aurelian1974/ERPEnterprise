CREATE OR ALTER PROCEDURE purch.usp_ReceiptReport_MarkSent
    @CompanyId int,
    @ReceiptId bigint
AS
BEGIN
    -- Marcheaza procesul-verbal trimis furnizorului (02.04, A4 4.5 pasul 4); emailul il pune handlerul in outbox, in aceeasi tranzactie. PV lipsa: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE purch.ReceiptReport SET SentToSupplierAt = SYSUTCDATETIME(), ModifiedAt = SYSUTCDATETIME() WHERE CompanyId = @CompanyId AND ReceiptId = @ReceiptId;
    IF @@ROWCOUNT = 0
        THROW 53017, N'Procesul-verbal nu există.', 1;
END;
