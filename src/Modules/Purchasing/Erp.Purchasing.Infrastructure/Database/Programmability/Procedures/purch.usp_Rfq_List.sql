CREATE OR ALTER PROCEDURE purch.usp_Rfq_List
    @CompanyId int,
    @Status    tinyint = NULL
AS
BEGIN
    -- Lista cererilor de oferta (02.04 A2 11), cele mai noi intai, cu numarul de linii, furnizori si oferte active.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (500) r.Id, r.Number, r.DocDate, u.DisplayName AS BuyerName, r.ResponseDueAt, r.[Status],
           (SELECT COUNT(*) FROM purch.RfqLine WHERE RfqId = r.Id) AS LineCount,
           (SELECT COUNT(*) FROM purch.RfqSupplier WHERE RfqId = r.Id) AS SupplierCount,
           (SELECT COUNT(*) FROM purch.SupplierQuotation WHERE RfqId = r.Id AND [Status] IN (3, 4, 5, 6)) AS QuotationCount,
           r.EstimatedValueRon
    FROM purch.Rfq AS r JOIN core.[User] AS u ON u.Id = r.BuyerUserId
    WHERE r.CompanyId = @CompanyId AND (@Status IS NULL OR r.[Status] = @Status)
    ORDER BY r.Id DESC;
END;
GO
