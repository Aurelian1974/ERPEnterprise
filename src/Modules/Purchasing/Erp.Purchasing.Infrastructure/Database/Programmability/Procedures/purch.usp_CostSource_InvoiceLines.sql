CREATE OR ALTER PROCEDURE purch.usp_CostSource_InvoiceLines
    @CompanyId int,
    @InvoiceId bigint
AS
BEGIN
    -- Liniile de cost de achizitie (LineKind 3) ale unei facturi validate a firmei, pentru alegerea de pe a6-02 si a6-03 (02.04 A6 4.4, 4.5; R144), cu documentul care a
    -- consumat fiecare linie (purch.LandedCostConsumption): NIR-ul de import (ConsumerKind 1; numarul lipseste cat e in ciorna) sau repartizarea CA (ConsumerKind 2, fara
    -- numar, deci se arata dupa data). Numai citire: refuzul liniei consumate ramane la salvare (53655). Factura altei firme nu intoarce nimic (SP-25); documentul
    -- consumator se citeste tot pe firma: identificatorul, numarul, data si gestiunea vin numai din NIR-ul sau din CA-ul firmei, iar pentru un document al altei firme
    -- ramane numai felul lui. ConsumerWarehouseId = gestiunea NIR-ului, pentru ascunderea NIR-urilor din gestiunile nepermise utilizatorului (A4 8).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.Id, l.LineNumber, v.Name AS VariantName, l.NetAmountRon,
           CASE WHEN c.ReceiptId IS NOT NULL THEN CONVERT(tinyint, 1) WHEN c.LandedCostId IS NOT NULL THEN CONVERT(tinyint, 2) END AS ConsumerKind,
           COALESCE(r.Id, a.Id) AS ConsumerId, r.Number AS ConsumerNumber, COALESCE(r.ReceiptDate, a.AllocationDate) AS ConsumerDate,
           r.WarehouseId AS ConsumerWarehouseId
    FROM purch.SupplierInvoice AS i
    JOIN purch.SupplierInvoiceLine AS l ON l.InvoiceId = i.Id AND l.LineKind = 3
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    LEFT JOIN purch.LandedCostConsumption AS c ON c.SourceType = 'SupplierInvoiceLine' AND c.SourceLineId = l.Id
    LEFT JOIN purch.GoodsReceipt AS r ON r.Id = c.ReceiptId AND r.CompanyId = @CompanyId
    LEFT JOIN purch.LandedCostAllocation AS a ON a.Id = c.LandedCostId AND a.CompanyId = @CompanyId
    WHERE i.Id = @InvoiceId AND i.CompanyId = @CompanyId AND i.[Status] = 3
    ORDER BY l.LineNumber;
END;
