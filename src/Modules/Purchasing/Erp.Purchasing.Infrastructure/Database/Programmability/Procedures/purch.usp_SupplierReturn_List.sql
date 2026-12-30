CREATE OR ALTER PROCEDURE purch.usp_SupplierReturn_List
    @CompanyId int,
    @Status    tinyint = NULL,
    @PartnerId int = NULL,
    @ReceiptId bigint = NULL
AS
BEGIN
    -- Retururile la furnizor ale firmei (02.04, A4 3.5), cele mai noi intai; filtrabile pe stare, furnizor sau NIR-ul sursa (fisa NIR-ului arata retururile legate).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) r.Id, r.Number, r.PartnerId, p.Name AS PartnerName, r.WarehouseId, r.ReturnDate, r.[Status], r.CurrencyCode, r.NetAmount, r.NetAmountRon, r.VatAmountRon,
           r.ExpectCreditNote, r.ReversalOfId, r.RowVersion
    FROM purch.SupplierReturn AS r
    JOIN core.Partner AS p ON p.Id = r.PartnerId
    WHERE r.CompanyId = @CompanyId AND (@Status IS NULL OR r.[Status] = @Status) AND (@PartnerId IS NULL OR r.PartnerId = @PartnerId)
      AND (@ReceiptId IS NULL OR EXISTS (SELECT 1 FROM purch.SupplierReturnLine AS l JOIN purch.GoodsReceiptLine AS rl ON rl.Id = l.SourceReceiptLineId
                                         WHERE l.ReturnId = r.Id AND rl.ReceiptId = @ReceiptId))
    ORDER BY r.ReturnDate DESC, r.Id DESC;
END;
