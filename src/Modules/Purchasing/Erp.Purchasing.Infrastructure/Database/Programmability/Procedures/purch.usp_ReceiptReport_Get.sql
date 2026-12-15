CREATE OR ALTER PROCEDURE purch.usp_ReceiptReport_Get
    @CompanyId int,
    @ReceiptId bigint
AS
BEGIN
    -- Procesul-verbal al unui NIR (02.04, A4 3.4): antetul (gol daca nu exista) si membrii.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT p.Id, p.ReceiptId, p.Number, p.ReportDate, p.Conclusion, p.SentToSupplierAt, p.RowVersion
    FROM purch.ReceiptReport AS p WHERE p.CompanyId = @CompanyId AND p.ReceiptId = @ReceiptId;

    SELECT m.UserId, m.ExternalName, m.ExternalDocument, m.ExternalCapacity, m.[Role], m.Signed
    FROM purch.ReceiptReportMember AS m JOIN purch.ReceiptReport AS p ON p.Id = m.ReportId
    WHERE p.CompanyId = @CompanyId AND p.ReceiptId = @ReceiptId
    ORDER BY m.[Role], m.Id;
END;
