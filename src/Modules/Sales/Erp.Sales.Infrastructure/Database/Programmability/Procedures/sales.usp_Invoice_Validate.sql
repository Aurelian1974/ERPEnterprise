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
    -- versiune diferita (52017). Intoarce versiunea noua si avizele inchise.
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
                                        AND k.State = 2), 0) > 0);

    -- Avizul intern al facturii cu livrare e facturat integral de ea.
    UPDATE sales.SalesDeliveryNote SET [Status] = 4, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE InvoiceId = @Id AND IsInvoiceDelivery = 1 AND [Status] = 3;

    COMMIT;
    SELECT RowVersion FROM sales.SalesInvoice WHERE Id = @Id;
    SELECT Id FROM @Closed;
END;
