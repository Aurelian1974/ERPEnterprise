CREATE OR ALTER FUNCTION sales.fn_SalesOrderLineDelivery (@CompanyId int)
RETURNS TABLE
AS
RETURN
    -- Livrarile pe linia comenzii (V4 3.3, 3.1, V1 3.3): livrat net = avizele validate (orice stare dupa validare) minus stornarile validate (AV-STO), stornat,
    -- cantitatea din avizele directe inca in ciorna (fara stornarile in ciorna ale refuzului si fara AV-DL, numarate in pregatire) si cantitatea in pregatire pe dispozitii (lansate sau in pregatire: cerut;
    -- pregatite: pregatit), fara ce a ajuns deja pe avize validate din dispozitie. Legaturile DELIVER raman active si dupa stornare (consumul brut); sursa
    -- comenzii adauga inapoi cantitatea stornata, ca restul de livrat sa fie corect (sales.usp_SalesDocument_Source).
    SELECT x.SalesOrderLineId, SUM(x.Delivered) AS DeliveredQtyBase, SUM(x.Reversed) AS ReversedQtyBase, SUM(x.Draft) AS DraftQtyBase,
           SUM(x.Preparing) AS PreparingQtyBase
    FROM (
        SELECT dl.SalesOrderLineId,
               CASE WHEN d.IsReversal = 0 AND d.[Status] <> 1 THEN dl.QtyBase WHEN d.IsReversal = 1 AND d.[Status] = 3 THEN -dl.QtyBase ELSE 0 END AS Delivered,
               CASE WHEN d.IsReversal = 1 AND d.[Status] = 3 THEN dl.QtyBase ELSE 0 END AS Reversed,
               CASE WHEN d.IsReversal = 0 AND d.[Status] = 1 AND dl.DeliveryOrderLineId IS NULL THEN dl.QtyBase ELSE 0 END AS Draft,
               CAST(0 AS decimal(19,6)) AS Preparing
        FROM sales.SalesDeliveryNoteLine AS dl
        JOIN sales.SalesDeliveryNote AS d ON d.Id = dl.DeliveryNoteId
        WHERE d.CompanyId = @CompanyId AND dl.SalesOrderLineId IS NOT NULL AND d.[Status] <> 9
        UNION ALL
        SELECT ol.SalesOrderLineId, 0, 0, 0,
               CASE WHEN p.Qty > 0 THEN p.Qty ELSE 0 END
        FROM sales.DeliveryOrderLine AS ol
        JOIN sales.DeliveryOrder AS o ON o.Id = ol.DeliveryOrderId
        CROSS APPLY (SELECT CASE WHEN o.[Status] = 6 THEN ol.QtyPicked ELSE ol.QtyRequested END
                            - ISNULL((SELECT SUM(nl.QtyBase) FROM sales.SalesDeliveryNoteLine AS nl JOIN sales.SalesDeliveryNote AS n ON n.Id = nl.DeliveryNoteId
                                      WHERE nl.DeliveryOrderLineId = ol.Id AND n.IsReversal = 0 AND n.[Status] NOT IN (1, 9)), 0) AS Qty) AS p
        WHERE o.CompanyId = @CompanyId AND o.[Status] IN (3, 5, 6)
    ) AS x
    GROUP BY x.SalesOrderLineId;
