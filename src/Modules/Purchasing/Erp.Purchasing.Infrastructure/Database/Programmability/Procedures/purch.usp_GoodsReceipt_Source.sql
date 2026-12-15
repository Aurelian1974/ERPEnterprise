CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_Source
    @CompanyId   int,
    @Mode        tinyint,
    @Ids         nvarchar(max) = NULL,
    @Statuses    nvarchar(max) = NULL,
    @PartnerId   int = NULL,
    @WarehouseId int = NULL,
    @CurrencyCode char(3) = NULL
AS
BEGIN
    -- NIR-ul ca document sursa pentru legaturi (02.04, A4 6; ILinkableDocumentSource din Nucleu 3.6.2): factura (A5), returul (A4.3) si costurile de achizitie (A6) il
    -- consuma pe linie, in cantitate acceptata de baza. @Mode 1: NIR-urile cu disponibil pentru asistentul de generare; @Mode 2: liniile NIR-urilor din @Ids (JSON) cu
    -- starea documentului si AcceptedQtyBase (zero pe liniile stornate si pe NIR-ul de stornare, A4 4.10), doar din firma data; 3: cate NIR-uri folosesc o tranzactie (@Ids = identificatorul ei).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT r.Id AS DocumentId, r.Number, r.ReceiptDate AS DocDate, r.[Status], r.PartnerId, p.Name AS PartnerName, r.CurrencyCode
        FROM purch.GoodsReceipt AS r JOIN core.Partner AS p ON p.Id = r.PartnerId
        WHERE r.CompanyId = @CompanyId AND r.Number IS NOT NULL AND r.IsReversal = 0
          AND (@Statuses IS NULL OR r.[Status] IN (SELECT TRY_CAST([value] AS tinyint) FROM OPENJSON(@Statuses)))
          AND (@PartnerId IS NULL OR r.PartnerId = @PartnerId) AND (@WarehouseId IS NULL OR r.WarehouseId = @WarehouseId)
          AND (@CurrencyCode IS NULL OR r.CurrencyCode = @CurrencyCode)
          AND EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS l WHERE l.ReceiptId = r.Id AND l.AcceptedQty > 0
                      AND NOT EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS x WHERE x.ReversalOfLineId = l.Id))
        ORDER BY r.ReceiptDate DESC, r.Id DESC;
    ELSE IF @Mode = 2
        SELECT r.Id AS DocumentId, l.Id AS LineId, r.[Status] AS DocumentStatus, CASE WHEN r.IsReversal = 1 OR EXISTS (SELECT 1 FROM purch.GoodsReceiptLine AS x WHERE x.ReversalOfLineId = l.Id) THEN CAST(0 AS decimal(19,6)) ELSE l.AcceptedQtyBase END AS Qty, v.Code + N' · ' + v.Name AS Label, u.Code AS Unit
        FROM purch.GoodsReceipt AS r
        JOIN purch.GoodsReceiptLine AS l ON l.ReceiptId = r.Id
        JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
        WHERE r.CompanyId = @CompanyId AND r.Id IN (SELECT TRY_CAST([value] AS bigint) FROM OPENJSON(@Ids))
        ORDER BY r.Id, l.LineNumber;
    ELSE
        SELECT COUNT(*) AS Total FROM purch.GoodsReceipt WHERE TransactionTypeId = TRY_CAST(@Ids AS int);
END;
