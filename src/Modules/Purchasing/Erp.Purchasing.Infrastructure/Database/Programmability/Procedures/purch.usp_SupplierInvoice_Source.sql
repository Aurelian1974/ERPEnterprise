CREATE OR ALTER PROCEDURE purch.usp_SupplierInvoice_Source
    @CompanyId    int,
    @Mode         tinyint,
    @Ids          core.BigIdList READONLY,
    @Statuses     core.IdList READONLY,
    @PartnerId    int = NULL,
    @WarehouseId  int = NULL,
    @CurrencyCode char(3) = NULL,
    @TransactionTypeId int = NULL
AS
BEGIN
    -- Factura ca document sursa (02.04, A5; Nucleu 3.6.2): nota de credit FS-FF (grupul CREDIT), NIR-ul din factura NIR-FF (RECEIVE, doar liniile de marfa), DVI-ul si
    -- NIR-ul de import (A6). @Mode 1: facturile validate (nu notele de credit); 2: liniile facturilor din @Ids (core.BigIdList), in cantitate de baza, doar din firma data;
    -- 3: cate facturi folosesc tranzactia @TransactionTypeId.
    -- CreditedAssetQty: din linia de imobilizare (NonStockAssetKind > 0), cat au scazut notele de credit din factura validate; registrul de imobilizari preia numai restul
    -- (grupurile ASSET_IN, CIP_IN; R214). Pe celelalte linii e 0.
    -- ReinvoicedQty: cat au creditat notele „se refactureaza” validate; furnizorul factureaza din nou marfa, deci din linie nu se mai face alt NIR (grupul RECEIVE; R218).
    -- @Statuses (core.IdList, valorile starii) e mereu filtru: lista goala = niciun document (apelantul trimite starile permise de tranzactie, niciodata „fara filtru”).
    -- Cifrele (SP-29): SupplierInvoice.DocKind 1 Factura, 2 Avans (3 Nota de credit, exclusa); starile facturii (Status) din @Statuses: 1 Ciorna, 2 In aprobare,
    -- 3 Validata, 4 Stornata, 9 Anulata; NonStockAssetKind 1 mijloc fix, 2 investitie in curs (0 linie obisnuita).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Mode = 1
        SELECT i.Id AS DocumentId, ISNULL(i.Number, i.SupplierDocNo) AS Number, i.DocumentDate AS DocDate, i.[Status], i.PartnerId, p.Name AS PartnerName, i.CurrencyCode
        FROM purch.SupplierInvoice AS i JOIN core.Partner AS p ON p.Id = i.PartnerId
        WHERE i.CompanyId = @CompanyId AND i.DocKind IN (1, 2) AND i.Number IS NOT NULL AND i.IsInternalReversal = 0
          AND i.[Status] IN (SELECT CONVERT(tinyint, s.Id) FROM @Statuses AS s)
          AND (@PartnerId IS NULL OR i.PartnerId = @PartnerId) AND (@WarehouseId IS NULL OR i.WarehouseId = @WarehouseId)
          AND (@CurrencyCode IS NULL OR i.CurrencyCode = @CurrencyCode)
        ORDER BY i.DocumentDate DESC, i.Id DESC;
    ELSE IF @Mode = 2
        SELECT i.Id AS DocumentId, l.Id AS LineId, i.[Status] AS DocumentStatus, l.QtyBase AS Qty, v.Code + N' · ' + v.Name AS Label, u.Code AS Unit,
               CASE WHEN l.NonStockAssetKind = 0 THEN CAST(0 AS decimal(19,6))
                    ELSE ISNULL((SELECT SUM(-c.QtyBase) FROM purch.fn_InvoiceLineCreditNotes(@CompanyId, l.Id) AS c WHERE c.[Status] = 3 AND c.IsRebate = 0), 0)
               END AS CreditedAssetQty,
               ISNULL((SELECT SUM(-c.QtyBase) FROM purch.fn_InvoiceLineCreditNotes(@CompanyId, l.Id) AS c WHERE c.[Status] = 3 AND c.IsReinvoiced = 1), 0) AS ReinvoicedQty
        FROM purch.SupplierInvoice AS i
        JOIN purch.SupplierInvoiceLine AS l ON l.InvoiceId = i.Id
        JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
        JOIN core.UnitOfMeasure AS u ON u.Id = l.UomId
        WHERE i.CompanyId = @CompanyId AND i.Id IN (SELECT x.Id FROM @Ids AS x)
        ORDER BY i.Id, l.LineNumber;
    ELSE
        SELECT COUNT(*) AS Total FROM purch.SupplierInvoice WHERE TransactionTypeId = @TransactionTypeId;
END;
