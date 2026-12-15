CREATE OR ALTER PROCEDURE sales.usp_Return_List
    @CompanyId int,
    @UserId    int,
    @Today     date,
    @Status    tinyint = NULL,
    @PartnerId int = NULL,
    @Search    nvarchar(50) = NULL,
    @From      date = NULL,
    @To        date = NULL,
    @Pending   bit = 0
AS
BEGIN
    -- Retururile firmei (02.03, V6 3.1, ecranul v6-01), pe portofoliul utilizatorului; cele mai noi primele (cel mult 500). @Pending = 1: doar cele
    -- receptionate cu linii fara decizie. Cautarea dupa numar nu tine cont de majuscule (NumberKey, SQL-24), dupa client sau dupa documentul clientului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    DECLARE @Key nvarchar(50) = UPPER(@Search);
    SELECT TOP (500) r.Id, r.Number, r.DocDate, tt.Code AS TransactionCode, r.PartnerId, pa.Name AS PartnerName, r.DeliveryNoteId,
           d.Number AS DeliveryNoteNumber, rc.Name AS ReasonName, r.[Status], x.QtyAnnounced, x.QtyReceived, p.PendingLines, r.CostAmountRon, r.ReceivedAt,
           r.CreditNoteId, c.Number AS CreditNoteNumber, r.ApprovalValidUntil
    FROM sales.CustomerReturn AS r
    JOIN core.TransactionType AS tt ON tt.Id = r.TransactionTypeId
    JOIN core.Partner AS pa ON pa.Id = r.PartnerId
    JOIN sales.ReasonCode AS rc ON rc.Id = r.ReasonId
    LEFT JOIN sales.SalesDeliveryNote AS d ON d.Id = r.DeliveryNoteId
    LEFT JOIN sales.SalesInvoice AS c ON c.Id = r.CreditNoteId
    CROSS APPLY (SELECT ISNULL(SUM(l.QtyAnnounced), 0) AS QtyAnnounced, ISNULL(SUM(l.QtyReceived), 0) AS QtyReceived,
                        ISNULL(SUM(CASE WHEN l.Disposition = 5 AND l.QtyReceived > 0 THEN 1 ELSE 0 END), 0) AS Undecided
                 FROM sales.CustomerReturnLine AS l WHERE l.ReturnId = r.Id) AS x
    CROSS APPLY (SELECT CASE WHEN r.[Status] = 3 THEN x.Undecided ELSE 0 END AS PendingLines) AS p
    WHERE r.CompanyId = @CompanyId AND (@Status IS NULL OR r.[Status] = @Status) AND (@PartnerId IS NULL OR r.PartnerId = @PartnerId)
      AND (@From IS NULL OR r.DocDate >= @From) AND (@To IS NULL OR r.DocDate <= @To) AND (@Pending = 0 OR p.PendingLines > 0)
      AND (@Search IS NULL OR r.NumberKey LIKE N'%' + @Key + N'%' OR pa.Name LIKE N'%' + @Search + N'%' OR r.CustomerDocRef LIKE N'%' + @Search + N'%')
      AND (@Scope = 1 OR r.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today)))
    ORDER BY r.DocDate DESC, r.Id DESC;
END;
