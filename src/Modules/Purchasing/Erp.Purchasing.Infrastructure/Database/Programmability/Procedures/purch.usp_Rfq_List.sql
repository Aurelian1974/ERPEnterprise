CREATE OR ALTER PROCEDURE purch.usp_Rfq_List
    @CompanyId int,
    @Status    tinyint = NULL,
    @From      date = NULL,
    @To        date = NULL,
    @AfterId   bigint = NULL,
    @Take      int = 500
AS
BEGIN
    -- Lista cererilor de oferta (02.04 A2 11), cele mai noi intai, cu numarul de linii, furnizori si oferte active, pe stare si perioada.
    -- Pe pagini (SP-10): @Take cereri de dupa ultima citita (@AfterId; NULL = prima pagina, cat arata ecranul). RECOMPILE: filtre optionale (SP-11).
    -- Starea cererii (Rfq.Status): 1 ciorna, 3 trimisa, 4 inchisa, 5 atribuita, 9 anulata. Ofertele numarate (SupplierQuotation.Status): 3 inregistrata, 4 inchisa, 5 acceptata, 6 respinsa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (@Take) r.Id, r.Number, r.DocDate, u.DisplayName AS BuyerName, r.ResponseDueAt, r.[Status],
           (SELECT COUNT(*) FROM purch.RfqLine WHERE RfqId = r.Id) AS LineCount,
           (SELECT COUNT(*) FROM purch.RfqSupplier WHERE RfqId = r.Id) AS SupplierCount,
           (SELECT COUNT(*) FROM purch.SupplierQuotation WHERE RfqId = r.Id AND [Status] IN (3, 4, 5, 6)) AS QuotationCount,
           r.EstimatedValueRon
    FROM purch.Rfq AS r JOIN core.[User] AS u ON u.Id = r.BuyerUserId
    WHERE r.CompanyId = @CompanyId AND (@Status IS NULL OR r.[Status] = @Status)
      AND (@From IS NULL OR r.DocDate >= @From) AND (@To IS NULL OR r.DocDate <= @To) AND (@AfterId IS NULL OR r.Id < @AfterId)
    ORDER BY r.Id DESC
    OPTION (RECOMPILE);
END;
GO
