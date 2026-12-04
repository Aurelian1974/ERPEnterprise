CREATE OR ALTER FUNCTION sales.fn_SalesOrderLineDelivery (@CompanyId int)
RETURNS TABLE
AS
RETURN
    -- Livrarile pe linia comenzii (V4 3.3, V1 3.3): livrat net = avizele validate (orice stare dupa validare) minus stornarile lor (AV-STO), stornat si
    -- cantitatea din avizele inca in ciorna. Legaturile DELIVER raman active si dupa stornare (consumul brut); sursa comenzii adauga inapoi cantitatea stornata,
    -- ca restul de livrat sa fie corect (sales.usp_SalesDocument_Source).
    SELECT dl.SalesOrderLineId,
           SUM(CASE WHEN d.[Status] <> 1 AND d.IsReversal = 0 THEN dl.QtyBase WHEN d.IsReversal = 1 THEN -dl.QtyBase ELSE 0 END) AS DeliveredQtyBase,
           SUM(CASE WHEN d.IsReversal = 1 THEN dl.QtyBase ELSE 0 END) AS ReversedQtyBase,
           SUM(CASE WHEN d.[Status] = 1 THEN dl.QtyBase ELSE 0 END) AS DraftQtyBase
    FROM sales.SalesDeliveryNoteLine AS dl
    JOIN sales.SalesDeliveryNote AS d ON d.Id = dl.DeliveryNoteId
    WHERE d.CompanyId = @CompanyId AND dl.SalesOrderLineId IS NOT NULL AND d.[Status] <> 9
    GROUP BY dl.SalesOrderLineId;
