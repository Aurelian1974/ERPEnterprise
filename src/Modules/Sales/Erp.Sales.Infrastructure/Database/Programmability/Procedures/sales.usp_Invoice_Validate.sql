CREATE OR ALTER PROCEDURE sales.usp_Invoice_Validate
    @CompanyId        int,
    @Id               bigint,
    @Number           nvarchar(30),
    @Prefix           nvarchar(20),
    @Year             smallint,
    @Costs            nvarchar(max),
    @EInvoiceStatus   tinyint,
    @EInvoiceDeadline date = NULL,
    @RowVersion       binary(8),
    @UserId           int
AS
BEGIN
    -- Validarea facturii (02.03, V5 3.2 pasii 4–7), in tranzactia comenzii aplicatiei, dupa activarea legaturilor: seria numarului alocat, data nu inaintea
    -- ultimei facturi validate din serie (52503, Codul fiscal art. 319: numerotare in ordine cronologica), costul liniilor, starea Validata, starea si termenul
    -- e-Factura; avizele facturate integral (fara rest dupa stornari si legaturile INVOICE active) trec in Inchis. Doar ciorna (52504). Lipsa (52020);
    -- versiune diferita (52017). V5.2: regularizarea nu depaseste restul avansului pe cota nici baza pozitiva a facturii pe cota (52520, verificat sub blocarea
    -- facturilor de avans); raportul de consum facturat trece in Facturat (4). Intoarce versiunea noua si avizele inchise.
    -- Tot sub blocarea lor, facturile de avans regularizate se recitesc: se regularizeaza numai avansul validat (3) sau incasat (4); cel stornat intre
    -- salvarea ciornei si validare (8) ori ajuns in alta stare e refuzat (52520). Starile facturii: 1 ciorna, 3 validata, 4 incasata, 8 stornata.
    -- Starile avizului: 3 validat, 6 plecat, 7 livrat, 4 inchis.
    -- Starile raportului de consum (sales.ConsignmentReport): 3 validat, 4 facturat. Starea legaturii (core.DocumentLink.State): 2 activa.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Status tinyint, @Current binary(8), @DocDate date;
    SELECT @Status = [Status], @Current = RowVersion, @DocDate = DocDate FROM sales.SalesInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 52020, N'Factura nu există în firmă.', 1;
    IF @Current <> @RowVersion
        THROW 52017, N'Factura a fost schimbată de alt utilizator; reîncărcați datele.', 1;
    IF @Status <> 1
        THROW 52504, N'Factura este deja validată.', 1;

    DECLARE @SeriesId int = (SELECT TOP (1) s.Id FROM core.NumberSeries AS s JOIN core.DocumentType AS dt ON dt.Id = s.DocumentTypeId
                             WHERE s.CompanyId = @CompanyId AND dt.Code = N'Sales.Invoice' AND s.PrefixKey = UPPER(@Prefix) AND s.[Year] = @Year
                             ORDER BY s.IsDefault DESC, s.Id);
    IF @SeriesId IS NULL
        THROW 52020, N'Seria numărului facturii nu există în firmă.', 1;
    IF EXISTS (SELECT 1 FROM sales.SalesInvoice WITH (UPDLOCK) WHERE NumberSeriesId = @SeriesId AND [Status] IN (3, 4, 8) AND DocDate > @DocDate)
        THROW 52503, N'Data facturii este înaintea ultimei facturi validate din serie; numerele se alocă în ordinea datelor.', 1;

    IF EXISTS (SELECT 1 FROM sales.SalesInvoiceLine WHERE InvoiceId = @Id AND AdvanceInvoiceId IS NOT NULL)
    BEGIN
        DECLARE @Advances TABLE (Id bigint PRIMARY KEY);
        INSERT INTO @Advances (Id)
        SELECT a.Id FROM sales.SalesInvoice AS a WITH (UPDLOCK, HOLDLOCK)
        WHERE a.Id IN (SELECT AdvanceInvoiceId FROM sales.SalesInvoiceLine WHERE InvoiceId = @Id AND AdvanceInvoiceId IS NOT NULL);

        IF EXISTS (SELECT 1 FROM sales.SalesInvoice AS a JOIN @Advances AS x ON x.Id = a.Id WHERE a.[Status] NOT IN (3, 4))
            THROW 52520, N'Se regularizează doar facturile de avans validate ale clientului.', 1;

        IF EXISTS (
            SELECT 1
            FROM (SELECT l.AdvanceInvoiceId, l.VatCategoryCode, l.VatPercent FROM sales.SalesInvoiceLine AS l
                  WHERE l.InvoiceId = @Id AND l.AdvanceInvoiceId IS NOT NULL GROUP BY l.AdvanceInvoiceId, l.VatCategoryCode, l.VatPercent) AS k
            CROSS APPLY (SELECT ISNULL(SUM(al.NetAmount), 0) AS Base FROM sales.SalesInvoiceLine AS al
                         WHERE al.InvoiceId = k.AdvanceInvoiceId AND al.VatCategoryCode = k.VatCategoryCode AND al.VatPercent = k.VatPercent) AS b
            CROSS APPLY (SELECT ISNULL(-SUM(sl.NetAmount), 0) AS Settled FROM sales.SalesInvoiceLine AS sl JOIN sales.SalesInvoice AS si ON si.Id = sl.InvoiceId
                         WHERE sl.AdvanceInvoiceId = k.AdvanceInvoiceId AND sl.VatCategoryCode = k.VatCategoryCode AND sl.VatPercent = k.VatPercent
                           AND (si.Id = @Id OR si.[Status] IN (3, 4))) AS s
            WHERE s.Settled > b.Base)
            THROW 52520, N'Regularizarea depășește restul avansului pe cotă.', 1;

        IF EXISTS (
            SELECT 1 FROM sales.SalesInvoiceLine AS l WHERE l.InvoiceId = @Id
            GROUP BY l.VatCategoryCode, l.VatPercent
            HAVING SUM(CASE WHEN l.AdvanceInvoiceId IS NOT NULL THEN -l.NetAmount ELSE 0 END) > SUM(CASE WHEN l.AdvanceInvoiceId IS NULL THEN l.NetAmount ELSE 0 END))
            THROW 52520, N'Regularizarea depășește baza facturii pe cotă.', 1;
    END;

    UPDATE l SET UnitCostRon = c.UnitCostRon, CostAmountRon = c.CostAmountRon
    FROM sales.SalesInvoiceLine AS l
    JOIN OPENJSON(@Costs) WITH (LineId bigint, UnitCostRon decimal(19,6), CostAmountRon decimal(19,4)) AS c ON c.LineId = l.Id
    WHERE l.InvoiceId = @Id;

    UPDATE sales.SalesInvoice
    SET Number = @Number, NumberSeriesId = @SeriesId, [Status] = 3, EInvoiceStatus = @EInvoiceStatus, EInvoiceDeadline = @EInvoiceDeadline,
        CostAmountRon = ISNULL((SELECT SUM(CostAmountRon) FROM sales.SalesInvoiceLine WHERE InvoiceId = @Id), 0),
        ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    DECLARE @Closed TABLE (Id bigint PRIMARY KEY);
    UPDATE d SET [Status] = 4, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    OUTPUT inserted.Id INTO @Closed (Id)
    FROM sales.SalesDeliveryNote AS d
    WHERE d.IsInvoiceDelivery = 0 AND d.[Status] IN (3, 6, 7)
      AND d.Id IN (SELECT dl.DeliveryNoteId FROM sales.SalesInvoiceLine AS l JOIN sales.SalesDeliveryNoteLine AS dl ON dl.Id = l.DeliveryNoteLineId
                   WHERE l.InvoiceId = @Id)
      AND NOT EXISTS (SELECT 1 FROM sales.SalesDeliveryNoteLine AS l
                      WHERE l.DeliveryNoteId = d.Id
                        AND l.QtyBase
                            - ISNULL((SELECT SUM(x.QtyBase) FROM sales.SalesDeliveryNoteLine AS x JOIN sales.SalesDeliveryNote AS xd ON xd.Id = x.DeliveryNoteId
                                      WHERE x.ReversalOfLineId = l.Id AND xd.[Status] = 3), 0)
                            - ISNULL((SELECT SUM(k.Qty) FROM core.DocumentLink AS k
                                      WHERE k.SourceDocumentType = N'Sales.DeliveryNote' AND k.SourceLineId = l.Id AND k.ConsumptionGroup = 'INVOICE'
                                        AND k.State = 2), 0)
                            - ISNULL((SELECT SUM(rl.UninvoicedQty) FROM sales.CustomerReturnLine AS rl WHERE rl.DeliveryNoteLineId = l.Id), 0) > 0);

    UPDATE r SET [Status] = 4, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM sales.ConsignmentReport AS r JOIN sales.SalesInvoice AS i ON i.ConsignmentReportId = r.Id
    WHERE i.Id = @Id AND r.[Status] = 3;

    -- Avizul intern al facturii cu livrare e facturat integral de ea.
    UPDATE sales.SalesDeliveryNote SET [Status] = 4, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE InvoiceId = @Id AND IsInvoiceDelivery = 1 AND [Status] = 3;

    -- V7: faptul de vanzare se scrie in aceeasi tranzactie; daca scrierea esueaza, factura nu se valideaza (52800 la a doua scriere).
    EXEC sales.usp_Fact_Write @CompanyId = @CompanyId, @InvoiceId = @Id;

    COMMIT;
    SELECT RowVersion FROM sales.SalesInvoice WHERE Id = @Id;
    SELECT Id FROM @Closed;
END;
