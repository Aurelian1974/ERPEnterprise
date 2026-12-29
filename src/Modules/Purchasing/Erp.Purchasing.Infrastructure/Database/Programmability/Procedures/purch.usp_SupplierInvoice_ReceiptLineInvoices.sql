CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_ReceiptLineInvoices
    @CompanyId      int,
    @ReceiptLineIds core.BigIdList READONLY,
    @ExcludeIds     core.BigIdList READONLY
AS
BEGIN
    -- Facturile care tin azi liniile de NIR date (02.04, A5 4.11; R210, livrarea 2): pentru mesajul refuzului la stornarea unei note de credit „se refactureaza”,
    -- cand NIR-ul eliberat de ea a fost refacturat intre timp. @ReceiptLineIds = Id-urile liniilor de NIR; @ExcludeIds = facturile corectate de nota
    -- (celelalte linii ale lor tin pe drept NIR-ul). Intoarce numarul intern si al furnizorului, data, starea si cine a creat factura; doar din firma data.
    -- Cifrele: core.DocumentLink.State 1 = legatura in ciorna (factura noua inca nevalidata, care rezerva NIR-ul), 2 = activa (factura validata).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT DISTINCT i.Id, i.Number, i.SupplierDocNo, i.DocumentDate, i.[Status], u.DisplayName AS CreatedByName
    FROM @ReceiptLineIds AS j
    JOIN core.DocumentLink AS d ON d.SourceDocumentType = 'Purchasing.GoodsReceipt' AND d.SourceLineId = j.Id AND d.ConsumptionGroup = 'INVOICE'
                               AND d.CompanyId = @CompanyId AND d.DestDocumentType = 'Purchasing.SupplierInvoice' AND d.State IN (1, 2)
    JOIN purch.SupplierInvoice AS i ON i.Id = d.DestDocumentId AND i.CompanyId = @CompanyId
    LEFT JOIN core.[User] AS u ON u.Id = i.CreatedBy
    WHERE NOT EXISTS (SELECT 1 FROM @ExcludeIds AS x WHERE x.Id = i.Id)
    ORDER BY i.Id;
END;
