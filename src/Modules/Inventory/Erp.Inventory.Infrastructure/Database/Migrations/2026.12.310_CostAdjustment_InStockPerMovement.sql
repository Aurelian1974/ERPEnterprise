-- Ajustarile care schimba valoarea stocului (InStock 1; 02.05, S3 3.2, 3.4, 3.5) scrise inainte de R212: cate una pe miscare, legata de iesirea ei, cum le
-- compara refacerea cheii cu cele noi ca sa publice diferenta. Cifrele: Kind 1 = recalculare (la InStock 1, diferenta costului impus al returului la
-- furnizor), 2 = regularizarea negativului; InStock 0 = urma unei schimbari deja scrise pe miscare.

-- Regularizarea scrisa la CMP nu-si purta iesirea: e ultima iesire a cheii dinaintea receptiei care a acoperit minusul (documentul scris pe rand), ca la
-- inregistrarea de acum.
UPDATE a SET MovementId = COALESCE(o.Id, r.Id, l.Id)
FROM inv.CostAdjustment AS a
OUTER APPLY (SELECT TOP (1) m.Id, m.MovementDate, m.PostingSeq FROM inv.StockMovement AS m
             WHERE m.WarehouseId = a.WarehouseId AND ISNULL(m.DepotId, 0) = ISNULL(a.DepotId, 0) AND m.ItemVariantId = a.ItemVariantId
               AND ISNULL(m.LotId, 0) = ISNULL(a.LotId, 0) AND m.QtyBase > 0 AND m.SourceDocumentType = a.SourceDocumentType
               AND m.SourceDocumentId = a.SourceDocumentId
             ORDER BY m.MovementDate, m.PostingSeq) AS r
OUTER APPLY (SELECT TOP (1) m.Id FROM inv.StockMovement AS m
             WHERE m.WarehouseId = a.WarehouseId AND ISNULL(m.DepotId, 0) = ISNULL(a.DepotId, 0) AND m.ItemVariantId = a.ItemVariantId
               AND ISNULL(m.LotId, 0) = ISNULL(a.LotId, 0) AND m.QtyBase < 0
               AND (m.MovementDate < r.MovementDate OR (m.MovementDate = r.MovementDate AND m.PostingSeq < r.PostingSeq))
             ORDER BY m.MovementDate DESC, m.PostingSeq DESC) AS o
OUTER APPLY (SELECT TOP (1) m.Id FROM inv.StockMovement AS m
             WHERE m.WarehouseId = a.WarehouseId AND ISNULL(m.DepotId, 0) = ISNULL(a.DepotId, 0) AND m.ItemVariantId = a.ItemVariantId
               AND ISNULL(m.LotId, 0) = ISNULL(a.LotId, 0)
             ORDER BY m.MovementDate DESC, m.PostingSeq DESC) AS l
WHERE a.InStock = 1 AND a.MovementId IS NULL;

ALTER TABLE inv.CostAdjustment ADD CONSTRAINT CK_CostAdjustment_InStockMovement CHECK (InStock = 0 OR MovementId IS NOT NULL);

-- Diferenta returului se scria inca o data la fiecare refacere a cheii, iar in contabilitate ajungea numai cea de la inregistrarea returului. Ramane aceea: prima
-- pe miscare, scrisa odata cu ea (in acelasi minut), nu de un document CA. Celelalte ies, iar cheile lor intra in coada: refacerea pune ajustarea corecta si
-- publica diferenta, la data returului (ajustarea unui document CA purta data lui), deci cheia intra de la cea mai veche dintre ele. Soldurile lunare construite cu
-- ele se refac.
DECLARE @Removed TABLE (CompanyId int NOT NULL, WarehouseId int NOT NULL, DepotId int NULL, ItemVariantId int NOT NULL, LotId int NULL, FromDate date NOT NULL);

WITH Numbered AS (
    SELECT a.Id, a.SourceDocumentType, a.CreatedAt, m.CreatedAt AS PostedAt, LEAST(a.AccountingDate, m.AccountingDate) AS FromDate,
        ROW_NUMBER() OVER (PARTITION BY a.MovementId ORDER BY a.Id) AS N
    FROM inv.CostAdjustment AS a
    JOIN inv.StockMovement AS m ON m.Id = a.MovementId
    WHERE a.Kind = 1 AND a.InStock = 1
)
DELETE a
OUTPUT deleted.CompanyId, deleted.WarehouseId, deleted.DepotId, deleted.ItemVariantId, deleted.LotId, n.FromDate
    INTO @Removed (CompanyId, WarehouseId, DepotId, ItemVariantId, LotId, FromDate)
FROM inv.CostAdjustment AS a
JOIN Numbered AS n ON n.Id = a.Id
WHERE n.N > 1 OR n.SourceDocumentType = 'CA' OR n.CreatedAt > DATEADD(minute, 1, n.PostedAt);

UPDATE p SET IsStale = 1
FROM inv.StockMonthlyPeriod AS p
JOIN (SELECT CompanyId, MIN(FromDate) AS FromDate FROM @Removed GROUP BY CompanyId) AS r ON r.CompanyId = p.CompanyId
WHERE p.IsStale = 0 AND p.PeriodEnd >= r.FromDate;

UPDATE q SET FromDate = r.FromDate
FROM inv.CostRecalcQueue AS q
JOIN (SELECT WarehouseId, ISNULL(DepotId, 0) AS DepotKey, ItemVariantId, ISNULL(LotId, 0) AS LotKey, MIN(FromDate) AS FromDate FROM @Removed
      GROUP BY WarehouseId, ISNULL(DepotId, 0), ItemVariantId, ISNULL(LotId, 0)) AS r
    ON r.WarehouseId = q.WarehouseId AND r.DepotKey = q.DepotKey AND r.ItemVariantId = q.ItemVariantId AND r.LotKey = q.LotKey
WHERE q.FromDate > r.FromDate;

INSERT INTO inv.CostRecalcQueue (CompanyId, WarehouseId, DepotId, ItemVariantId, LotId, FromDate)
SELECT r.CompanyId, r.WarehouseId, r.DepotId, r.ItemVariantId, r.LotId, MIN(r.FromDate)
FROM @Removed AS r
WHERE NOT EXISTS (SELECT 1 FROM inv.CostRecalcQueue AS q WHERE q.WarehouseId = r.WarehouseId AND q.DepotKey = ISNULL(r.DepotId, 0)
                  AND q.ItemVariantId = r.ItemVariantId AND q.LotKey = ISNULL(r.LotId, 0))
GROUP BY r.CompanyId, r.WarehouseId, r.DepotId, r.ItemVariantId, r.LotId;
