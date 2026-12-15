CREATE OR ALTER PROCEDURE purch.usp_GoodsReceipt_Sources
    @CompanyId int,
    @Id        bigint
AS
BEGIN
    -- Sursele liniilor unui NIR generat (02.04, A4 4.2): pentru fiecare linie sursa, linia NIR-ului, documentul si linia sursa si cantitatea deja rezervata in ciorna
    -- (legaturi RECEIVE in stare 1) de acest NIR pe linia sursa, in UM de baza. Handlerul reface cu ele cererea de legaturi cand se schimba cantitatile acceptate si afla
    -- documentele sursa de reluat la validare sau anulare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.LineId AS DestLineId, s.SourceDocumentType, s.SourceDocumentId, s.SourceLineId,
           ISNULL((SELECT SUM(d.Qty) FROM core.DocumentLink AS d
                   WHERE d.DestDocumentType = 'Purchasing.GoodsReceipt' AND d.DestDocumentId = @Id AND d.DestLineId = s.LineId AND d.SourceDocumentType = s.SourceDocumentType
                     AND d.SourceLineId = s.SourceLineId AND d.State = 1), 0) AS DraftQty
    FROM purch.GoodsReceiptLineSource AS s
    JOIN purch.GoodsReceiptLine AS l ON l.Id = s.LineId
    JOIN purch.GoodsReceipt AS r ON r.Id = l.ReceiptId
    WHERE r.Id = @Id AND r.CompanyId = @CompanyId
    ORDER BY s.LineId, s.Id;
END;
