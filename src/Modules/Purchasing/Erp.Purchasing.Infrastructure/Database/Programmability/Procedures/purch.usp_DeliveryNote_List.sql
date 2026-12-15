CREATE OR ALTER PROCEDURE purch.usp_DeliveryNote_List
    @CompanyId   int,
    @Status      tinyint = NULL,
    @PartnerId   int = NULL,
    @OnlyPending bit = 0
AS
BEGIN
    -- Lista avizelor furnizorilor (02.04, A4 4.1, 10): dupa stare si furnizor; @OnlyPending = doar avizele sosite si cele in receptie („Avize nerecepționate”),
    -- cu cantitatea de baza de pe aviz si cea receptionata.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT n.Id, n.Number, n.PartnerId, p.Name AS PartnerName, n.WarehouseId, n.SupplierDocNo, n.SupplierDocDate, n.ArrivedAt, n.[Status], n.TransportUit,
           (SELECT SUM(l.QtyBase) FROM purch.SupplierDeliveryNoteLine AS l WHERE l.NoteId = n.Id) AS QtyBase,
           ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d JOIN purch.SupplierDeliveryNoteLine AS l ON l.Id = d.SourceLineId
                   WHERE d.SourceDocumentType = 'Purchasing.SupplierDeliveryNote' AND l.NoteId = n.Id AND d.ConsumptionGroup = 'RECEIVE' AND d.State = 2), 0) AS ReceivedBase,
           n.RowVersion
    FROM purch.SupplierDeliveryNote AS n
    JOIN core.Partner AS p ON p.Id = n.PartnerId
    WHERE n.CompanyId = @CompanyId AND (@Status IS NULL OR n.[Status] = @Status) AND (@PartnerId IS NULL OR n.PartnerId = @PartnerId)
      AND (@OnlyPending = 0 OR n.[Status] IN (1, 2))
    ORDER BY n.ArrivedAt DESC, n.Id DESC;
END;
